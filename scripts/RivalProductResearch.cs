using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private RivalProductResearchState _rivalProductResearch = new();

    internal void ConnectRivalProductResearchExits()
    {
        MarketCompetitionExited -= ReceiveRivalProductResearchExit;
        MarketCompetitionExited += ReceiveRivalProductResearchExit;
    }

    private string SaveRivalProductResearch() => JsonSerializer.Serialize(_rivalProductResearch);
    private void RestoreRivalProductResearch(JsonElement root)
    {
        _rivalProductResearch = RivalProductResearchState.Read(root, GameMonth);
        foreach (var product in _rivalProductResearch.SoftwareLibrary.Where(product => product.Release.ProductLine != null))
            FixF10SoftwareAudience.InitializeCustomers(product.Release, GameMonth);

    }

    private static readonly bool TechReferencePath =
#if DEBUG
        Environment.GetEnvironmentVariable("ECO_REFERENCE_PATH") == "1";
#else
        false;
#endif

    // Identity lookup only. No offers, finance, or staffing decisions survive the company boundary.
    private Dictionary<string, AIStudio> _planningStudios;
    private Dictionary<(string Language, int Year), (LanguageAdoptionInputs Inputs, double Showcase)> _rivalPlanningLanguageAdoption;
    private static readonly object WizardRivalSoftwareKey = new();

    internal IReadOnlyList<RivalSoftwareProduct> RivalSoftwareReleases() =>
        GameWizardPreview?.Get(WizardRivalSoftwareKey, ReadRivalSoftwareReleases) ?? ReadRivalSoftwareReleases();

    private IReadOnlyList<RivalSoftwareProduct> ReadRivalSoftwareReleases()
    {
        if (!TechReferencePath && _rivalProductResearch.SoftwareLibrary.Count == 0) return Array.Empty<RivalSoftwareProduct>();
        if (TechReferencePath)
        {
            var referenceStudios = RivalResearchStudios();
            return _rivalProductResearch.SoftwareLibrary.Where(product => referenceStudios.TryGetValue(product.CompanyId, out var studio) &&
                studio.IsOperating && B04SoftwareChannelOwner(studio) != null)
                .Select(product => product with { CompanyId = B04SoftwareChannelOwner(referenceStudios[product.CompanyId]) }).ToArray();
        }

        var releases = new List<RivalSoftwareProduct>();
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var product in _rivalProductResearch.SoftwareLibrary)
        {
            if (!owners.TryGetValue(product.CompanyId, out var owner))
            {
                var studio = _planningStudios == null ? FindLiveRivalStudioById(product.CompanyId) :
                    _planningStudios.GetValueOrDefault(product.CompanyId);
                owners.Add(product.CompanyId, owner = studio?.IsOperating == true ? B04SoftwareChannelOwner(studio) : null);
            }
            if (owner != null) releases.Add(product with { CompanyId = owner });
        }
        return releases.AsReadOnly();
    }

    internal void CreditRivalSoftwareRelease(SoftwareRelease release, long amount, string receipt)
    {
        if (amount <= 0) return;
        if (RivalSoftwareOwner(release) is { } owner)
            ReceiveStudioRevenue(owner, amount, StudioCashKind.Sale, $"software/{release.Plan.DesktopId}/{receipt}");
    }

    private void CreditRivalResearch(AIStudio studio, long amount, string tenderId, int milestone)
    {
        if (amount > 0)
            ReceiveStudioRevenue(studio, amount, StudioCashKind.Sale,
                FormattableString.Invariant($"software-custom/{tenderId}/milestone/{milestone}"));
    }

    internal bool TryChargeRivalSoftwareRelease(SoftwareRelease release, long amount) =>
        RivalSoftwareOwner(release) is { } owner && TrySpendRivalResearch(owner, amount, "software-breach/" + release.Plan.DesktopId);

    private AIStudio RivalSoftwareOwner(SoftwareRelease release)
    {
        var library = _rivalProductResearch.SoftwareLibrary;
        var product = TechReferencePath ? library.Find(entry => ReferenceEquals(entry.Release, release)) :
            _rivalSoftwareProducts.Find(library, release);
        if (product == null) return null;
        return TechReferencePath ? _competitor.Studios.Find(studio => studio.IsOperating &&
            CompetitorAI.IndustryStudioId(studio) == product.CompanyId) :
            FindLiveRivalStudioById(product.CompanyId);
    }
    internal IReadOnlyList<RivalProductResearchProject> ActiveRivalProductResearch() => _rivalProductResearch.Active;

    internal void CollectRivalProductLanguageProjects(int month, List<MarketLanguageUse> projects)
    {
        var studios = RivalResearchStudios();
        foreach (var project in _rivalProductResearch.Active)
        {
            var line = project.Software?.ProductLine;
            if (line == null || project.StartedMonth >= month ||
                !studios.TryGetValue(project.CompanyId, out var studio) || !studio.IsOperating || CourtFrozen(studio.Name) ||
                RivalResearchRoster(studio, TalentMarketDomain.Software).Length == 0) continue;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var target in line.Targets)
            {
                string language = SoftwareProductLine.DevelopmentLanguage(line, target);
                if (!TechAvailability.IsLanguageDeployedBy(project.CompanyId, language) ||
                    !B06SoftwareCanUse(project.CompanyId, target.SystemId, language, target.MajorVersion) || !seen.Add(language)) continue;
                string publisher = TechAvailability.GetLanguagePublisher(language);
                string owner = publisher == TechAvailabilityState.PlayerCompanyId ? "0" :
                    publisher != null && studios.TryGetValue(publisher, out var author) ? MarketOwner(author.Name) : null;
                projects.Add(new("rival-software/" + project.CompanyId + "/" + project.Id + "/" + language, language, owner,
                    StudioOfficeRegion(studio) ?? HomeRegion, MarketSystemForm(target.SystemId, MarketDeviceForm.Computer)));
            }
        }
    }

    private sealed record RivalResearchOption(AiResearchCandidate Candidate, TalentMarketDomain Domain, decimal Budget,
        Func<RivalProductResearchProject> Start)
    {
        internal Func<decimal, IReadOnlyDictionary<long, FundedSystemsQuote>> NativeHire { get; init; }
    }
    // OrderBy is stable: the active list records decision order and is saved in that order.
    // Generated project IDs are identity only (language IDs contain random GUIDs).
    private static IOrderedEnumerable<RivalProductResearchProject> OrderRivalProjects(IEnumerable<RivalProductResearchProject> projects) =>
        projects.OrderBy(project => project.StartedMonth);

    private IEnumerable<(TalentMarketDomain Domain, RivalProductResearchProject[] Projects, TalentApplicant[][] Crews,
        TalentApplicant[] Roster)> RivalResearchCrews(AIStudio studio, IEnumerable<RivalProductResearchProject> active, bool assignRotation)
    {
        var lines = active.ToLookup(project => DomainFor(project.Kind));
        var available = F19SignedRivalRoster(studio).Where(p => F19Work(p).Course == null).ToArray();
        var used = available.Where(p => lines.Contains(p.Domain)).Select(p => p.Id).ToHashSet();
        int activeGames = _competitor.UpcomingReleases.Count(title => title.studio == studio && title.monthsUntil > 0);
        if (activeGames > 0)
            used.UnionWith(F19GameRoster(studio).Where(p => p.Domain == TalentMarketDomain.Games && F19Work(p).Course == null)
                .OrderByDescending(F19RivalManagementAbility).ThenBy(p => p.Id).Take(activeGames).Select(p => p.Id));
        var systemsRoster = available.Where(p => p.Domain == TalentMarketDomain.Systems).ToArray();
        if (RivalSoftwareMaintaining(CompetitorAI.IndustryStudioId(studio)))
            used.UnionWith(available.Where(p => p.Domain == TalentMarketDomain.Software).Select(p => p.Id));
        used.UnionWith(systemsRoster.Select(p => p.Id));
        if (!lines.Contains(TalentMarketDomain.Systems))
            yield return (TalentMarketDomain.Systems, [], [], systemsRoster);
        foreach (var line in lines.OrderByDescending(line => line.Key == TalentMarketDomain.Systems))
        {
            var projects = OrderRivalProjects(line).ToArray();
            var roster = available.Where(p => p.Domain == line.Key).Concat(available.Where(p => !used.Contains(p.Id) &&
                MarketEmployee(p).Talent.HasDomain((TalentDomain)line.Key))).OrderBy(p => p.Id).ToArray();
            used.UnionWith(roster.Select(p => p.Id));
            var crews = projects.Select((project, index) => F19RivalProjectCrew(studio, project,
                roster.Where((_, seat) => seat % projects.Length == index).ToArray(), used, assignRotation)).ToArray();
            if (line.Key == TalentMarketDomain.Systems)
                roster = roster.Concat(crews.SelectMany(team => team)).DistinctBy(p => p.Id).ToArray();
            yield return (line.Key, projects, crews, roster);
        }
    }

    private bool RivalResearchCanContribute(RivalProductKind kind, TalentApplicant[] team)
    {
        // Match the production crew rules: software requires a software lead, and chip
        // design has two tracks rather than the generic research work formula.
        if (kind == RivalProductKind.Software)
            return team.Any(p => MarketEmployee(p).Talent.HasDomain(TalentDomain.Software));
        if (kind == RivalProductKind.Chip)
            return team.Any(p =>
            {
                var talent = MarketEmployee(p).Talent;
                return talent.Ability(TalentAbility.Microarchitecture).Level > 0 ||
                    talent.Ability(TalentAbility.InstructionSet).Level > 0;
            });
        return F19RivalTeamWork(kind, team, null) > 0m;
    }

    private IEnumerable<TalentMarketDomain> RivalResearchVacancies(AIStudio studio, RivalProductResearchProject[] active)
    {
        if (active.Length == 0) yield break;
        // Planning runs after attendance/settlement. Preview the next close using current
        // signed contracts without committing a handover or rotation during planning.
        foreach (var (domain, projects, crews, _) in RivalResearchCrews(studio, active, assignRotation: false))
            if (projects.Where((project, index) => project.CompletedPersonMonths < project.RequiredPersonMonths &&
                    !RivalResearchCanContribute(project.Kind, F19RivalResearchManagement(studio, project, crews[index]).Reports)).Any())
                yield return domain;
    }

    // MonthClosePhase.ResearchProgress: only previously committed work can advance.
    internal void AdvanceRivalProductResearch()
    {
        if (!RivalProductResearchEnabled() || _rivalProductResearch.LastProgressMonth >= GameMonth) return;
        var studios = RivalResearchStudios();
        using var f19Scope = PrepareF19Work(studios.Values);
        var activeByCompany = _rivalProductResearch.Active.ToLookup(project => project.CompanyId, StringComparer.Ordinal);
        var companies = activeByCompany.Select(group => group.Key)
            .Concat(OsProjects.Products.Select(product => product.CompanyId))
            .Concat(OsProjects.FollowUps.Select(work => work.CompanyId))
            .Where(companyId => companyId != ProductResearchCompany).Distinct(StringComparer.Ordinal).ToArray();
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Research.AdvanceProjects", GameMonth))
#endif
        foreach (string companyId in companies)
        {
            if (!studios.TryGetValue(companyId, out var studio) || !studio.IsOperating)
            {
                StopRivalProductResearch(companyId);
                continue;
            }
            if (CourtFrozen(studio.Name)) continue;
            bool autonomous = EcoCanResearch(studio);
            bool Allowed(RivalProductResearchProject project) => HardwareVenturePreparing(studio.Name)
                ? project.Kind == RivalProductKind.Driver && IsHardwarePreparationDriver(studio.Name, project.Id)
                : autonomous || project.Software?.F09CustomOrder != null ||
                EcoCanResearch(studio, DomainFor(project.Kind) switch {
                    TalentMarketDomain.Systems => EmpireKind.OS, TalentMarketDomain.Languages => EmpireKind.Compiler,
                    TalentMarketDomain.Software => EmpireKind.Software, _ => EmpireKind.Hardware }) ||
                project.Kind == RivalProductKind.OperatingSystem && EcoCanResearch(studio, EmpireKind.Hardware);
            foreach (var (domain, projects, crews, roster) in RivalResearchCrews(studio,
                         activeByCompany[companyId].Where(project => project.StartedMonth < GameMonth && Allowed(project)), assignRotation: true))
            {
                if (domain == TalentMarketDomain.Systems)
                {
                    AdvanceRivalOperatingSystems(companyId, studio, projects, crews, roster);
                    continue;
                }
                // Allocate each signed employee's time at most once, even when several bets use the same specialty.
                for (int index = 0; index < projects.Length; index++)
                {
                    var project = projects[index];
                    var team = crews[index];
                    decimal previous = project.CompletedPersonMonths;
                    var crew = F19RivalResearchManagement(studio, project, team);
                    bool finished = AdvanceRivalProject(studio, project, crew.Reports, crew.Factor, out double softwareAttendance, out var shares);
                    double attendance = project.Kind == RivalProductKind.Software ? softwareAttendance :
                        F19RivalResearchAttendance(project, crew.Reports, crew.Factor, previous, shares);
                    if (project.Kind == RivalProductKind.Chip)
                    {
                        if (project.CompletedPersonMonths > previous) F19PracticeRivalManagement(studio, crew.Supervisor, research: true);
                    }
                    else
                    {
#if DEBUG
                        using var workTiming = new RivalCloseMeasurement("Rival.Research.RecordWork", GameMonth);
#endif
                        F19RecordRivalWork(studio, project, crew, previous, attendance);
                    }
                    if (!finished) continue;
                    F19CompleteRivalResearch(studio, project);
                    FinishRivalResearch(project);
                }
            }
        }
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Research.Maintenance", GameMonth))
#endif
        AdvanceRivalSoftwareMaintenance(studios);
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Research.PlanMaintenance", GameMonth))
#endif
        PlanRivalSoftwareMaintenance(studios);
#if DEBUG
        using (new RivalCloseMeasurement("Rival.Research.Certify", GameMonth))
#endif
        SettleRivalDriverCertifications();
        _rivalProductResearch.LastProgressMonth = GameMonth;
    }

    // MonthClosePhase.RivalSettlement: let the brain pick only structurally valid, funded proposals.
    internal void PlanRivalProductResearch()
    {
        if (!RivalProductResearchEnabled() || _rivalProductResearch.LastPlanningMonth >= GameMonth) return;
        // Planning can train staff, buy SDKs and start projects, but does not publish systems or ship devices.
        // Published software and installed hardware can be shared. Eligibility and launch forecasts stay live.
        var installedMarket = new RivalResearchInstalledMarket(this, GameMonth, shareSoftwareSetup: true);
        var studios = RivalResearchStudios();
        // Preparations and incomplete boards have live eligibility and SKU resolution.
        // Keep their full source enumeration when such inputs are present.
        var driverCatalog = TechReferencePath
#if DEBUG
            || DriverResearchReference
#endif
            ? null : ReadPlanningDriverCatalog();
#if DEBUG
        if (DriverResearchTiming) _driverResearchCounts = new();
#endif
        try
        {
            if (!TechReferencePath) _planningStudios = studios;
            if (!TechReferencePath) IndexPlanningBoards();
            // Planning starts work and can buy training, which becomes ready in a later month.
            // Completed deployments, platform support, and released products are fixed here.
            // Language business changes (promotions, standards and certifications) are read live.
            if (ReuseSoftwareQuoteSetup()) _rivalPlanningLanguageAdoption = new();
            PlanResearchForStudios(studios, installedMarket, driverCatalog);
#if DEBUG
            if (SteamManager.QaIsolationActive) Godot.GD.Print($"RESEARCH ACTIVE month={GameMonth} total={_rivalProductResearch.Active.Count} software={_rivalProductResearch.Active.Count(p => p.Kind == RivalProductKind.Software)}");
#endif
        }
        finally
        {
            _rivalPlanningLanguageAdoption = null;
            _languageLaunchOwners = null;
            _planningBoards = null;
            _planningStudios = null;
#if DEBUG
            if (_driverResearchCounts is { } counts)
            {
                _driverResearchCounts = null;
                Godot.GD.Print(FormattableString.Invariant($"RIVAL_DRIVER_RESEARCH month={GameMonth} indexed={counts.IndexedCompanies} reference={counts.ReferenceCompanies} catalogs={counts.CatalogReads} pairs={counts.Pairs} ownership={counts.OwnershipMatches} authorizations={counts.Authorizations} interest={counts.InterestCalculations} salesRows={counts.SalesRows}"));
            }
#endif
        }
        _rivalProductResearch.LastPlanningMonth = GameMonth;
    }

    internal decimal EcoFirstResearchReserve(AIStudio studio) =>
        LanguageResearchNumbers.PersonMonthCost((decimal)RivalRegionalStartingPay(studio));

    private LanguageOrientation[] MissingRivalLanguageTypes()
    {
        var covered = new HashSet<LanguageOrientation>();
        foreach (var id in TechAvailability.AvailableLanguageIds)
            if (TechHistoryCatalog.Current.FindLanguage(id) is { } language)
                covered.Add(CatalogLanguagePlan(language).Primary);
        foreach (var language in LanguageResearch.Supplement.PublishedLanguages)
            if (language.Plan != null && TechAvailability.IsLanguageAvailable(language.LanguageId))
                covered.Add(language.Plan.Primary);
        foreach (var project in LanguageResearch.Projects)
            if (project.IsActive && project.Plan != null) covered.Add(project.Plan.Primary);
        return Enum.GetValues<LanguageOrientation>().Where(type => !covered.Contains(type))
            .OrderBy(type => Industry.Replay.DomainSeed(FormattableString.Invariant($"language-gap/{GameMonth}/{type}"))).ToArray();
    }

    private static bool LanguageInnovationDue(ulong draw) => draw % 12 == 0;
#if DEBUG
    internal static void CheckLanguageFit()
    {
        var fresh = new LanguageFit(LanguageOrientation.System, null, new(80, 80, 80, 80), 0);
        var stale = fresh with { Age = 60 };
        var weak = stale with { Panel = stale.Panel with { Reliability = 20 } };
        var business = fresh with { Primary = LanguageOrientation.Business };
        const SoftwareCategory use = SoftwareCategory.SystemTools;
        if (fresh.Score(use) <= stale.Score(use) || stale.Score(use) <= weak.Score(use) ||
            fresh.Score(use) <= business.Score(use) || business.Score(SoftwareCategory.Office) <= fresh.Score(SoftwareCategory.Office))
            throw new InvalidOperationException("Language suitability ordering");
        for (ulong i = 0; i < 120; i++)
            if (LanguageInnovationDue(i) != (i % 12 == 0)) throw new InvalidOperationException("Innovation draw");
        var updated = new FixF11Release(2, 1) { UpdatedMonth = 60 };
        if (JsonSerializer.Deserialize<FixF11Release>(JsonSerializer.Serialize(updated)) != updated ||
            JsonSerializer.Deserialize<FixF11Release>("{}")?.UpdatedMonth != null) throw new InvalidOperationException("Release roundtrip");
        Godot.GD.Print($"LANGUAGE FIT PASS fresh={fresh.Score(use)} stale={stale.Score(use)} weak={weak.Score(use)}");
    }
#endif

    private void StartMissingRivalLanguage(Dictionary<string, AIStudio> studios, RivalResearchInstalledMarket market)
    {
        var gaps = MissingRivalLanguageTypes();
#if DEBUG
        foreach (var project in LanguageResearch.Projects)
            if (project.Plan != null && project.CompanyId != ProductResearchCompany)
                Godot.GD.Print($"LANGUAGE PROGRESS month={GameMonth} id={project.Id} catalog={project.Plan.HistoricalLanguageId ?? "custom"} type={project.Plan.Primary} tier={project.Plan.Tier} state={project.State} work={project.CompletedPersonMonths}/{project.RequiredPersonMonths} spent={project.Spent} published={TechAvailability.IsLanguageAvailable(project.LanguageId)}");
#endif
        bool innovation = gaps.Length == 0;
        ulong draw = Industry.Replay.DomainSeed(FormattableString.Invariant($"language-innovation/{GameMonth}"));
        if (innovation && !LanguageInnovationDue(draw))
        {
#if DEBUG
            Godot.GD.Print($"LANGUAGE COVERAGE month={GameMonth} gaps= scanned=0");
#endif
            return;
        }
        if (innovation)
        {
            var types = Enum.GetValues<LanguageOrientation>();
            gaps = [types[(int)(Industry.Replay.DomainSeed(FormattableString.Invariant($"language-innovation-type/{GameMonth}")) % (ulong)types.Length)]];
        }
        var eligible = new List<string>();
        foreach (var (id, employer) in studios)
        {
            if (!CanPlanResearch(id) || !employer.IsOperating || employer.EmployeeCount <= 0) continue;
            var legal = PopulationCompany(employer.Name);
            if (legal?.InRestructuring == true || (!VenturePlanningDue(employer, legal, GameMonth) &&
                !Recruitment.Roster(employer.Name).Any(p => p.Domain == TalentMarketDomain.Languages && p.Contract != null))) continue;
            if (!CourtFrozen(employer.Name) && !EcoGameStartupProtected(employer) && !ControlsCorporateStudio(employer) &&
                FindRivalFirm(employer.Name) is not { Parent.Length: > 0 } && EcoCanResearch(employer, EmpireKind.Compiler))
                eligible.Add(id);
        }
#if DEBUG
        Godot.GD.Print($"LANGUAGE COVERAGE month={GameMonth} innovation={innovation} types={string.Join(",", gaps)} eligible={eligible.Count}");
#endif
        var signals = new Dictionary<AiResearchLine, double>();
        AIStudio recruit = null;
        decimal reserve = 0;
        int wageCap = 0;
        int licensed = 0, staffed = 0;
        var active = _rivalProductResearch.Active.ToLookup(p => p.CompanyId, StringComparer.Ordinal);
        foreach (var id in eligible.OrderBy(id => Industry.Replay.DomainSeed(FormattableString.Invariant($"language-developer/{GameMonth}/{id}")))
                     .ThenBy(id => id, StringComparer.Ordinal))
        {
            var studio = studios[id];
            var work = active[id].ToArray();
            if (work.Any(p => p.Kind == RivalProductKind.Language)) continue;
            decimal cash = RivalResearchAvailableCash(studio) - work.Sum(p => RemainingRivalResearchBudget(studio, p));
            if (cash <= 0) continue;
            bool compiler = TechParty(studio) is { } party && WorldTechnology.CanUseAt(party, "compiler", GameMonth);
            if (compiler) licensed++;
            var team = RivalResearchRoster(studio, TalentMarketDomain.Languages);
            if (!RivalResearchCanContribute(RivalProductKind.Language, team.Where(p => p.F19Work?.Course == null).ToArray()))
            {
                if (compiler && team.Length == 0 && recruit == null && cash > TalentMarket.PostingFee + TalentMarket.OfferFee &&
                    !Recruitment.Pending.Any(h => h.Company == studio.Name && h.Person.Domain == TalentMarketDomain.Languages) &&
                    !_rivalTalentDemand.Any(d => d.Company == studio.Name && d.Domain == TalentMarketDomain.Languages) &&
                    WorkforceEmployer(studio) && EcoResearchFunded(studio))
                {
                    var quote = BuildRivalResearchOptions(studio, id, CalendarYearAt(GameMonth), work, cash, signals, market,
                        firstLanguagesOnly: true, missingType: gaps[0]).FirstOrDefault(o => o.Candidate.StaffingShortfall);
                    if (quote != null)
                    {
                        wageCap = (int)Math.Clamp((cash - quote.Budget - TalentMarket.PostingFee - TalentMarket.OfferFee) / 3m, 0m, int.MaxValue);
                        if (wageCap > 0) { recruit = studio; reserve = quote.Budget; }
                    }
                }
                continue;
            }
            staffed++;
            foreach (var gap in gaps)
            foreach (var option in BuildRivalResearchOptions(studio, id, CalendarYearAt(GameMonth), work, cash, signals, market,
                         firstLanguagesOnly: true, missingType: gap))
            {
                if (!option.Candidate.AffordableAndStaffed || !option.Candidate.CanStartUnderSharedRules || option.Budget > cash) continue;
                if (option.Start() is not { } project) continue;
                _rivalProductResearch.Active.Add(project);
                RegisterRivalFundingProject(studio, project);
#if DEBUG
                Godot.GD.Print($"LANGUAGE START month={GameMonth} type={gap} company={id} project={project.Id} budget={option.Budget}");
#endif
                return;
            }
        }
        if (recruit != null) QueueEcoResearchHire(recruit, RivalProductKind.Language, wageCap, reserve);
#if DEBUG
        Godot.GD.Print($"LANGUAGE WAIT month={GameMonth} licensed={licensed} staffed={staffed} recruiting={recruit?.Name}");
#endif
    }

    private void PlanResearchForStudios(Dictionary<string, AIStudio> studios, RivalResearchInstalledMarket installedMarket, DriverCatalog driverCatalog = null)
    {
        // Shipments and OS installs settle outside planning. Channel access and release quotes stay live.
#if DEBUG
        bool checkEligibility = System.Environment.GetEnvironmentVariable("GDT_VERIFY_ELIGIBILITY") == "1";
#endif
        var historicalSystems = TechReferencePath ? null : new Lazy<TechHistorySystem[]>(() =>
            TechHistoryCatalog.Current.Systems.Where(s => FindOsHistory(s.Id) != null &&
                !TechAvailability.IsSystemAvailable(s.Id)).ToArray());
        var bareDesktops = TechReferencePath ? null : new Lazy<IndustryHardwareSystemSale[]>(() =>
            HardwareDevelopment.HardwareSystemSales.Where(row => row.Form == IndustryDevice.Desktop &&
                BareOsStock(row, GameMonth).HasValue && !string.IsNullOrEmpty(row.HardwareId)).ToArray());
        // Survey identities use a different key. Preserve the first match in the original studio order.
        Dictionary<string, AIStudio> surveyStudios = null;
        Func<string, AIStudio> findSurveyStudio = TechReferencePath ? null : id =>
            (surveyStudios ??= _competitor.Studios.Select(studio => (Id: TechParty(studio), Studio: studio))
                .DistinctBy(row => row.Id, StringComparer.Ordinal)
                .ToDictionary(row => row.Id, row => row.Studio, StringComparer.Ordinal)).GetValueOrDefault(id);
        var detailed = DetailedPlanningStudios(studios);
        StartMissingRivalLanguage(studios, installedMarket);
        var activeAtOpen = _rivalProductResearch.Active.ToLookup(p => p.CompanyId, StringComparer.Ordinal);
        var monthlyBackends = new Lazy<(string Language, B08IsaTarget Isa)[]>(SharedBackendPool);
#if DEBUG
        int fullReviews = 0, simpleReviews = 0, simpleOptions = 0, deferredReviews = 0;
#endif
        foreach (var (companyId, studio) in studios)
        {
#if DEBUG
            using var preparation = MeasureDriverResearchStage("Rival.Research.Preparation");
#endif
            if (!studio.IsOperating)
            {
                StopRivalProductResearch(companyId);
                driverCatalog?.Invalidate();
                continue;
            }
            F19SettleRivalTraining(studio);
            if (!CanPlanResearch(companyId)) continue;
            var company = PopulationCompany(studio.Name);
            if (!VenturePlanningDue(studio, company, GameMonth)) continue;
            if (company?.InRestructuring == true || CourtFrozen(studio.Name) || EcoGameStartupProtected(studio)) continue;
            bool peripheral = EcoPeripheral(studio);
            bool funded = EcoResearchFunded(studio);
            bool skip = peripheral && !funded;
            if (skip && company != null)
            {
                var kind = company.Divisions.Count == 0 ? EcoPopulationIndustry(company.Asset) : company.Divisions[0].Kind;
                skip = kind is not (EmpireKind.OS or EmpireKind.Software or EmpireKind.Compiler or EmpireKind.Hardware);
            }
#if DEBUG
            if (checkEligibility && skip != (!EcoCanResearch(studio) && !EcoCanResearch(studio, EmpireKind.OS) &&
                !EcoCanResearch(studio, EmpireKind.Software) && !EcoCanResearch(studio, EmpireKind.Compiler) &&
                !EcoCanResearch(studio, EmpireKind.Hardware))) throw new InvalidOperationException("Eligibility mismatch: " + companyId);
            EcoTechObserve(GameMonth, new { kind = "eligibility", month = GameMonth, companyId, peripheral, funded, skip });
#endif
            if (skip) continue;
            if (ControlsCorporateStudio(studio) || FindRivalFirm(studio.Name) is { Parent.Length: > 0 })
            {
                // Share sales retain the legal employer, its books, licenses and existing work.
                // Only continue the portfolio. New ventures remain with the controlling group.
                if (TechDepartmentActive(studio, EmpireKind.Compiler)) F11RunRivalLanguageBusiness(studio);
                if (TechDepartmentActive(studio, EmpireKind.OS))
                    PlanRivalOsLifecycle(companyId, studio, TechFreeCapital(studio), new());
                continue;
            }
            F11RunRivalLanguageBusiness(studio);
            var active = activeAtOpen[companyId].ToArray();
#if DEBUG
            if (DmExposureDecision.VerifyProjects && !active.SequenceEqual(_rivalProductResearch.Active.Where(p => p.CompanyId == companyId)))
                throw new InvalidOperationException("Research project index changed: " + companyId);
#endif
            if (funded && peripheral && active.Length == 0 && company != null &&
                !company.Divisions.Any(d => d.Kind is EmpireKind.Compiler or EmpireKind.OS or EmpireKind.Software or EmpireKind.Engine))
                EcoOpenResearchUnit(studio, EmpireKind.Software);
            F19PlanRivalTraining(studio, active);
            bool simple = !detailed.Contains(companyId);
            // Rotate by review ordinal, so even annual firms get a guaranteed turn.
            int cadence = !simple || company == null || company.Id <= 0 ? 1 : VentureDetail(studio) switch
            { VentureDepth.Full => 1, VentureDepth.Standard => 3, _ => 12 };
            int cycle = cadence == 1 ? 3 : 2;
            if (simple && (SharedRivalPoolKey(companyId, unchecked((int)(ReplayStreams?.Seed ?? 0UL))) % cycle + GameMonth / cadence) % cycle != 0)
            {
                if (TechDepartmentActive(studio, EmpireKind.OS))
                    PlanRivalOsLifecycle(companyId, studio, Math.Max(0m, RivalResearchAvailableCash(studio) -
                        active.Sum(project => RemainingRivalResearchBudget(studio, project))), new());
                if (active.Length > 0)
                    foreach (var vacancy in RivalResearchVacancies(studio, active).Distinct())
                        QueueRivalResearchHire(studio, vacancy);
#if DEBUG
                deferredReviews++;
#endif
                continue;
            }
            int level = (int)GlobalSettings.AiDecisionDifficulty;
            var personality = company != null && BoardFor(company.Id) is { } board
                ? IndustryAiBrain.PersonalityFor(board.Species) : AiCompanyPersonality.Content;
            decimal available = RivalResearchAvailableCash(studio) - active.Sum(project => RemainingRivalResearchBudget(studio, project));
            available = Math.Max(0m, available);
            var signals = FixF23ResearchSignals(studio, level);
            var marketEvidence = DmAdvisorResearchDirections(studio, findSurveyStudio);
            var context = new AiResearchDecisionContext(level, GameMonth, unchecked((int)(ReplayStreams?.Seed ?? 0UL)),
                companyId, personality, available > 0, active.Length != 0 || _competitor.UpcomingReleases.Any(release => release.studio == studio),
                active.Select(project => project.DirectionId).ToArray()) { ReliableIntelligence = signals.Count > 0 };
            int year = CalendarYearAt(GameMonth);
            Dictionary<string, RivalResearchOption> options;
#if DEBUG
            preparation?.Dispose();
            using (new RivalCloseMeasurement("Rival.Research.Options", GameMonth))
#endif
            {
                var pool = BuildRivalResearchOptions(studio, companyId, year, active, available, signals, installedMarket, driverCatalog, bareDesktops, historicalSystems, monthlyBackends);
                if (simple) pool = pool.Take(2);
                options = pool.ToDictionary(option => option.Candidate.Id, StringComparer.Ordinal);
#if DEBUG
                if (simple) { simpleReviews++; simpleOptions += options.Count; } else fullReviews++;
#endif
            }
#if DEBUG
            using var selection = MeasureDriverResearchStage("Rival.Research.SelectAndStart");
#endif
            var candidates = options.Values.Select(option => option.Candidate).Select(candidate =>
                marketEvidence.Positive.Contains(candidate.Line) ? candidate with { Score = candidate.Score * 1.15 } :
                marketEvidence.Negative.Contains(candidate.Line) && !candidate.HistoricalEntry
                    ? candidate with { Score = candidate.Score * .85 } : candidate).ToArray();
            var directions = new HashSet<string>(context.ActiveDirections, StringComparer.Ordinal);
            List<RivalProductResearchProject> newProjects = null;
#if DEBUG
            bool witness = string.Equals(Godot.OS.GetEnvironment("ECO_RESEARCH_WITNESS"), companyId, StringComparison.Ordinal);
            if (witness) EcoTechObserve(GameMonth, new { kind = "research_witness_decision", month = GameMonth, companyId,
                available, peripheral, funded, context.CashAmple, context.HasAnyActiveProject, context.ReliableIntelligence,
                active = active.Select(p => new { p.Id, p.DirectionId, p.CompletedPersonMonths }).ToArray(),
                candidates = options.Values.Select(option => new { option.Budget, option.Candidate }).ToArray() });
#endif
            foreach (var selected in IndustryAiBrain.ChooseResearch(context, candidates))
            {
                var option = options[selected.Id];
                if (available < option.Budget) {
#if DEBUG
                    if (witness) EcoTechObserve(GameMonth, new { kind = "research_witness_selected", month = GameMonth,
                        companyId, selected.Id, available, option.Budget, result = "budget" });
#endif
                    continue;
                }
                var project = option.Start();
#if DEBUG
                if (witness) EcoTechObserve(GameMonth, new { kind = "research_witness_selected", month = GameMonth,
                    companyId, selected.Id, available, option.Budget, result = project == null ? "revalidation" : "started" });
#endif
                if (project == null) continue;
                // Driver starts change FollowUps, which is always read live. Other starts
                // can change development inputs, so lazily rebuild before the next quote.
                if (project.Kind != RivalProductKind.Driver) driverCatalog?.Invalidate();
                available -= option.Budget;
                _rivalProductResearch.Active.Add(project);
                RegisterRivalFundingProject(studio, project);
                if (marketEvidence.Evidence.Contains(selected.Line))
                    DmAdvisorStageDecision(TechParty(studio), GameMonth, 0, "rival-research", null, selected.Id,
                        marketEvidence.Evidence[selected.Line], project.Id);
#if DEBUG
                EcoTechObserve(GameMonth, new { kind = "start", month = GameMonth, companyId, project.Id, line = project.Kind.ToString(), option.Budget });
#endif
                directions.Add(project.DirectionId);
                (newProjects ??= new()).Add(project);
            }
            context = context with { HasAnyActiveProject = context.HasAnyActiveProject || newProjects != null, ActiveDirections = directions };
#if DEBUG
            selection?.Dispose();
            using var staffing = MeasureDriverResearchStage("Rival.Research.StaffingAndLifecycle");
#endif
            var hiring = new HashSet<TalentMarketDomain>();
            bool retrySoftwareHire = !peripheral && studio.EmployeeCount < 10 &&
                company is { Tier: CompetitorTier.Specialist, Divisions.Count: 2,
                    GroupDecision: { Action: IndustryGroupAction.Expand, Department: EmpireKind.Software } } &&
                TechDepartmentActive(studio, EmpireKind.Software);
            if ((peripheral || retrySoftwareHire) && active.Length == 0 && newProjects == null)
            {
                var kind = retrySoftwareHire ? RivalProductKind.Software : softwareFirst(studio);
                var domain = DomainFor(kind);
                if (!RivalResearchCanContribute(kind, RivalResearchRoster(studio, domain)))
                {
                    // Reserve this domain for the costed first hire. An ordinary research
                    // vacancy must not spend posting fees while the startup cannot fund it.
                    hiring.Add(domain);
                    if (funded && (kind != RivalProductKind.Software || options.Values.Any(option => option.Domain == domain &&
                        option.Candidate.CanStartUnderSharedRules && option.Candidate.StaffingShortfall)))
                    {
                        decimal reserve = EcoFirstResearchReserve(studio);
                        var office = QuoteStudioHiringOffices(studio, 1);
                        decimal hiringCash = available - reserve - office.MoveCost - 3m * office.Rent - TalentMarket.PostingFee - TalentMarket.OfferFee;
                        int cap = (int)Math.Clamp(hiringCash / 3m, 0m, int.MaxValue);
                        QueueEcoResearchHire(studio, kind, cap, reserve);
                    }
                }
                RivalProductKind softwareFirst(AIStudio firm) => TechDepartmentActive(firm, EmpireKind.Compiler) ? RivalProductKind.Compiler :
                    TechDepartmentActive(firm, EmpireKind.OS) ? RivalProductKind.OperatingSystem : RivalProductKind.Software;
            }
            PrepareRivalNativeOsHire(studio, options.Values, available, hiring);
            PlanRivalOsLifecycle(companyId, studio, available, hiring);
            foreach (var selected in IndustryAiBrain.ChooseResearchStaffing(context, candidates))
            {
                var option = options[selected.Id];
                if (option.NativeHire != null) continue;
                if (hiring.Add(option.Domain)) QueueRivalResearchHire(studio, option.Domain);
            }
            var nextClose = newProjects == null ? active : active.Concat(newProjects).ToArray();
            foreach (var domain in RivalResearchVacancies(studio, nextClose))
                if (hiring.Add(domain)) QueueRivalResearchHire(studio, domain);
        }
#if DEBUG
        if (detailed != null) Godot.GD.Print($"AI RESEARCH month={GameMonth} detailed={detailed.Count} fullReviews={fullReviews} simpleReviews={simpleReviews} simpleOptions={simpleOptions} deferred={deferredReviews}");
#endif
    }

    private void ReceiveRivalProductResearchExit(MarketCompetitionExitEvent exit)
    {
        foreach (var studio in _exitStudios?[exit.CompanyId] ?? _competitor.Studios.Where(studio => MarketOwner(studio.Name) == exit.CompanyId))
        {
            string company = CompetitorAI.IndustryStudioId(studio);
            if (exit.Kind == MarketCompetitionExitKind.Acquisition && studio.IsOperating) continue;
            StopRivalProductResearch(company);
            foreach (var product in _rivalProductResearch.SoftwareLibrary.Where(product => product.CompanyId == company))
                CancelSoftwareSponsorship(product.Release);
        }
    }

    private void FinishRivalResearch(RivalProductResearchProject project)
    {
        _rivalProductResearch.Active.Remove(project);
        if (project.CompletedPersonMonths == project.RequiredPersonMonths)
            _rivalProductResearch.FinishedDirections.Add(DirectionKey(project.CompanyId, project.DirectionId));
    }

    private void StopRivalProductResearch(string companyId)
    {
        foreach (var project in _rivalProductResearch.Active.Where(project => project.CompanyId == companyId).ToArray())
        {
            switch (project.Kind)
            {
                case RivalProductKind.Language: LanguageResearch.TryAbort(project.Id, companyId); break;
                case RivalProductKind.OperatingSystem: OsProjects.CancelProject(companyId, project.Id); break;
                case RivalProductKind.Driver:
                case RivalProductKind.OsMajor: OsProjects.FollowUps.RemoveAll(work => work.Id == project.Id && work.CompanyId == companyId); break;
                case RivalProductKind.Chip: CancelRivalChipResearch(project); break;
            }
            _rivalProductResearch.Active.Remove(project);
        }
    }

    private Dictionary<string, AIStudio> RivalResearchStudios() => _planningStudios ?? _competitor.Studios
        .OrderBy(CompetitorAI.IndustryStudioId, StringComparer.Ordinal)
        .ToDictionary(CompetitorAI.IndustryStudioId, StringComparer.Ordinal);

    private bool RivalProductResearchEnabled() => HasIndustryCampaign &&
        ModAPI.IsFeatureEnabled(ModAPI.Features.CompetitorSystem);

    private TalentApplicant[] RivalResearchRoster(AIStudio studio, TalentMarketDomain domain)
    {
        return F19SignedRivalRoster(studio).Where(employee => employee.Domain == domain).ToArray();
    }

    private static TalentMarketDomain DomainFor(RivalProductKind kind) => kind switch
    {
        RivalProductKind.HistoricalLanguage or RivalProductKind.Language or RivalProductKind.Compiler => TalentMarketDomain.Languages,
        RivalProductKind.OperatingSystem or RivalProductKind.Driver or RivalProductKind.OsMajor => TalentMarketDomain.Systems,
        RivalProductKind.Software => TalentMarketDomain.Software,
        RivalProductKind.Chip => TalentMarketDomain.Hardware,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static string DirectionKey(string companyId, string directionId) => companyId + "/" + directionId;

    private decimal RemainingRivalResearchBudget(AIStudio studio, RivalProductResearchProject project)
    {
        var roster = RivalResearchRoster(studio, DomainFor(project.Kind));
        decimal wage = roster.Length == 0 ? (decimal)RivalRegionalStartingPay(studio) : roster.Average(person => (decimal)person.Salary);
        decimal budget = (project.RequiredPersonMonths - project.CompletedPersonMonths) * LanguageResearchNumbers.PersonMonthCost(wage);
        if (project.Kind == RivalProductKind.Chip && HardwareDevelopment.Chips.Find(chip => chip.Id == project.Id) is { TapeoutDueMonth: null } chip)
            budget += (decimal)IndustryHardwareDevelopmentState.MaskCost(chip.Spec.Process);
        return budget;
    }

    // Numeric §8: retain three months of actual staff costs before committing discretionary spend.
    private decimal RivalResearchDebtDue(AIStudio studio)
    {
        if (!HasIndustryCampaign) return 0m;
        int id = CompetitorCompanyId(studio.Name);
        var bank = Court.Companies.GetValueOrDefault(id);
        decimal bankDue = bank == null ? 0m : bank.BankCalled ? (decimal)bank.BankPayoff : (decimal)(bank.TermLoan?.Due ?? 0f);
        decimal bondDue = Industry.CompanyFinance?.GetValueOrDefault(id)?.BondDue ?? 0m;
        return Math.Max(0m, bankDue) + bondDue + B12RivalIncomeTaxDue(studio);
    }

    private bool TechDepartmentActive(AIStudio studio, EmpireKind kind) =>
        PopulationCompany(studio.Name) is { } company && CompetitorOperatesDepartment(company.Id, kind);

    private decimal TechFreeCapital(AIStudio studio)
    {
        string id = CompetitorAI.IndustryStudioId(studio);
        decimal committed = _rivalProductResearch.Active.Where(p => p.CompanyId == id)
            .Sum(p => RemainingRivalResearchBudget(studio, p));
        return Math.Max(0m, RivalResearchAvailableCash(studio) - committed);
    }

    private decimal RivalResearchAvailableCash(AIStudio studio) =>
        Math.Max(0m, studio.Wallet.Available - (decimal)studio.MonthlyStaffCost * 3m - (decimal)studio.SeniorPayrollDue - RivalResearchDebtDue(studio));

    private void PrepareRivalNativeOsHire(AIStudio studio, IEnumerable<RivalResearchOption> options, decimal available,
        HashSet<TalentMarketDomain> hiring)
    {
        // A paid recruitment round does not start a project or displace a live research direction.
        foreach (var option in options.Where(row => row.NativeHire != null)
            .OrderByDescending(row => row.Candidate.Score).ThenBy(row => row.Candidate.Id, StringComparer.Ordinal)) {
            if (option.NativeHire(available) is not { } hire) continue;
            if (!hiring.Add(TalentMarketDomain.Systems)) return;
            QueueFundedRivalSystemsRecruitment(studio, hire);
            return;
        }
        foreach (var option in options.Where(row => row.Domain == TalentMarketDomain.Systems && row.NativeHire == null &&
            row.Candidate.StaffingShortfall && row.Budget > 0 && row.Budget < available &&
            (row.Candidate.Id.StartsWith("os/independent/", StringComparison.Ordinal) ||
             row.Candidate.Id.StartsWith("os/custom/", StringComparison.Ordinal))).OrderByDescending(row => row.Candidate.Score))
        {
            decimal room = available - option.Budget - TalentMarket.PostingFee - TalentMarket.OfferFee;
            if (room < 3 || !hiring.Add(TalentMarketDomain.Systems)) return;
            int cap = (int)Math.Min(int.MaxValue, room / 3);
            var vacancy = new TalentVacancy(0, studio.Name, TalentMarketDomain.Systems, 0, TalentProgression.MaximumRank,
                1, cap, 100, GameMonth - TalentMarket.OfferMonths, false, true);
            var candidates = Recruitment.Matches(vacancy, GameMonth)
                .Where(p => RivalResearchCanContribute(RivalProductKind.OperatingSystem, [p]))
                .ToDictionary(p => p.Id, _ => new FundedSystemsQuote(cap, option.Budget));
            QueueFundedRivalSystemsRecruitment(studio, candidates);
            return;
        }
    }

    private void QueueRivalResearchHire(AIStudio studio, TalentMarketDomain domain)
    {
        // Numeric §4.4: one opening plus one offer. The recruitment service assesses and charges the actual fees.
        decimal cash = RivalResearchAvailableCash(studio);
        int wageCap = (int)Math.Min(int.MaxValue, Math.Max(0m, (cash - TalentMarket.PostingFee - TalentMarket.OfferFee) / 3m));
        if (wageCap > 0) QueueRivalRecruitment(studio.Name, domain, 0, TalentProgression.MaximumRank, 1, wageCap);
    }

    private bool TrySpendRivalResearch(AIStudio studio, decimal amount, string projectId)
    {
        if (amount < 0m || studio.Wallet.Available - (decimal)studio.SeniorPayrollDue - RivalResearchDebtDue(studio) < amount) return false;
        if (amount == 0m) return true;
        studio.OpenOperatingBooks(StudioPostingMonth);
        studio.PostCash(-(double)amount, StudioCashKind.Expense, "rival-research/" + projectId, exact: -amount);
        return true;
    }

    // Numeric §0.3: wages are reserved here and paid by BillStaff. Debit only the additional loaded project cost.
    private bool TryAttributeRivalResearchLabor(AIStudio studio, decimal loaded, decimal assignedBaseWages, string projectId)
    {
        decimal overhead = Math.Max(0m, loaded - assignedBaseWages);
        decimal payrollReserve = (decimal)studio.SeniorPayrollDue + (studio.Payroll?.BilledMonth == GameMonth ? 0m : (decimal)studio.MonthlyStaffCost);
        if (studio.Wallet.Available < payrollReserve + RivalResearchDebtDue(studio) + overhead || !TrySpendRivalResearch(studio, overhead, projectId)) return false;
        F21RecordResearch(studio, projectId, loaded);
#if DEBUG
        if (projectId?.StartsWith("ai-independent/", StringComparison.Ordinal) == true)
            EcoTechObserve(GameMonth, new { kind = "research", month = GameMonth, companyId = CompetitorAI.IndustryStudioId(studio),
                id = projectId, loaded, assignedBaseWages, overhead });
#endif
        return true;
    }
}
