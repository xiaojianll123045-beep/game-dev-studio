using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public partial class GameManager
{
    private IReadOnlyDictionary<string, string[]> _languageLaunchOwners;
    private (string Id, double Active) RivalLanguageLaunch(AIStudio studio, string company, RivalResearchInstalledMarket market)
    {
        var byOwner = _planningStudios == null ? TechAvailability.AvailableSystemsByPublisher()
            : _languageLaunchOwners ??= TechAvailability.AvailableSystemsByPublisher();
        if (!byOwner.TryGetValue(company, out var systems)) return default;
        string region = StudioOfficeRegion(studio) ?? HomeRegion;
        string best = null;
        double active = 0;
        foreach (var id in systems) {
            if (TechAvailability.GetSystemPublisher(id) != company || LanguageResearch.Supplement.FindSystem(id) == null ||
                OsProjects.FindProduct(id)?.LatestVersion?.SupportEndedMonth != null) continue;
            double reach = 0;
            if (market != null) foreach (var route in EcosystemDevelopmentRoutes(id, GameMonth))
                reach = Math.Max(reach, market.Read(region, route).Active);
            if (best == null || reach > active) { best = id; active = reach; }
        }
        return (best, active);
    }

    private int _rivalResearchPoolMonth = -1;
    private TechHistoryLanguage[] _rivalResearchLanguagePool = [];

    private IReadOnlyList<TechHistoryLanguage> SharedRivalLanguagePool(TechHistoryCatalog history)
    {
        if (!IsHistoricalOpening) return Array.Empty<TechHistoryLanguage>();
        if (_rivalResearchPoolMonth == GameMonth && _rivalResearchLanguagePool.Length != 0) return _rivalResearchLanguagePool;
        _rivalResearchPoolMonth = GameMonth;
        _rivalResearchLanguagePool = history.Languages
            .Where(language => language.PersonYears is > 0m)
            .OrderBy(language => SharedRivalPoolKey(language.Id, GameMonth))
            .ThenBy(language => language.Id, StringComparer.Ordinal)
            .Take(32).ToArray();
        return _rivalResearchLanguagePool;
    }

    private static uint SharedRivalPoolKey(string id, int month)
    {
        uint hash = 2166136261u ^ unchecked((uint)month * 16777619u);
        foreach (char ch in id) hash = unchecked((hash ^ ch) * 16777619u);
        return hash;
    }
    private IEnumerable<RivalResearchOption> BuildRivalResearchOptions(AIStudio studio, string companyId, int year,
        RivalProductResearchProject[] active, decimal cash, IReadOnlyDictionary<AiResearchLine, double> signals,
        RivalResearchInstalledMarket installedMarket = null, DriverCatalog driverCatalog = null,
        Lazy<IndustryHardwareSystemSale[]> bareDesktops = null, Lazy<TechHistorySystem[]> historicalSystems = null,
        Lazy<(string Language, B08IsaTarget Isa)[]> monthlyBackends = null, bool firstLanguagesOnly = false,
        LanguageOrientation? missingType = null)
    {
#if DEBUG
        using var setup = MeasureDriverResearchStage("Rival.Research.Options.Setup");
#endif
        var history = TechHistoryCatalog.Current;
        var firm = FindRivalFirm(studio.Name);
        bool compilerBusiness = TechDepartmentActive(studio, EmpireKind.Compiler);
        bool systemBusiness = TechDepartmentActive(studio, EmpireKind.OS);
        bool softwareBusiness = TechDepartmentActive(studio, EmpireKind.Software);
        int Window(int firstYear) => checked((firstYear - CampaignStartYear) * 12);
        bool Completed(string direction) => _rivalProductResearch.FinishedDirections.Contains(DirectionKey(companyId, direction));
        var activeDirections = !TechReferencePath && active.Length > 1
            ? active.Select(project => project.DirectionId).ToHashSet(StringComparer.Ordinal) : null;
        bool InUse(string direction) => activeDirections?.Contains(direction) ?? active.Any(project => project.DirectionId == direction);
        bool? outsideLanguage = null, outsideOs = null;
        bool ReadOutsideLanguage() => TechAvailability.AvailableLanguageIds.Any(id => id != "ASM" &&
            TechAvailability.GetLanguagePublisher(id) != companyId);
        bool ReadOutsideOs() => TechAvailability.AvailableSystemIds.Any(id => history.FindSystem(id)?.PersonYears > 0m &&
            TechAvailability.GetSystemPublisher(id) != companyId) || OsProjects.Products.Any(p => p.CompanyId != companyId);
        bool HasOutsideLanguage() => TechReferencePath ? ReadOutsideLanguage() : outsideLanguage ??= ReadOutsideLanguage();
        bool HasOutsideOs() => TechReferencePath ? ReadOutsideOs() : outsideOs ??= ReadOutsideOs();

        RivalProductResearchProject Project(RivalProductKind kind, string id, string direction, decimal work,
            bool historical = false, SoftwareProject software = null) => new()
        {
            Id = id, CompanyId = companyId, Kind = kind, DirectionId = direction, Historical = historical,
            StartedMonth = GameMonth, RequiredPersonMonths = work, Software = software
        };

        // The whole iterator is materialized before any option can start. Starts still check live staff and cash.
        var optionStaff = new Dictionary<TalentMarketDomain, (TalentApplicant[] Roster, decimal Wage)>();
        var optionStaffing = new Dictionary<RivalProductKind, bool>();
        double? compilerPremium = null;
        double ReadCompilerPremium() => 1 + Math.Log(1 + F11Commerce.Licenses.Count(row =>
            row.Seller == companyId && row.Fee > 0 && row.Expires > GameMonth));
        RivalResearchOption Option(string id, string direction, AiResearchLine line, RivalProductKind kind,
            int window, int? historical, bool competitorReleased, decimal work, decimal fixedCost,
            Func<RivalProductResearchProject> start, double opportunity = 1)
        {
            var domain = DomainFor(kind);
            if (!optionStaff.TryGetValue(domain, out var staff) || TechReferencePath)
            {
                var roster = RivalResearchRoster(studio, domain).Where(p => p.F19Work?.Course == null).ToArray();
                decimal wage = roster.Length == 0 ? (decimal)RivalRegionalStartingPay(studio) : roster.Average(p => (decimal)p.Salary);
                optionStaff[domain] = staff = (roster, wage);
            }
            decimal budget = work * LanguageResearchNumbers.PersonMonthCost(staff.Wage) + fixedCost;
            bool funded = cash >= budget && cash > 0m;
            if (!optionStaffing.TryGetValue(kind, out bool staffed) || TechReferencePath)
                optionStaffing[kind] = staffed = RivalResearchCanContribute(kind, staff.Roster);
            bool newLanguage = direction.StartsWith("language/", StringComparison.Ordinal);
            double forecast = newLanguage ? 0 : signals.GetValueOrDefault(line);
            // Give the existing business first claim on research when it has paying customers.
            if (!newLanguage && line == AiResearchLine.Language && compilerBusiness)
                opportunity += TechReferencePath ? ReadCompilerPremium() : compilerPremium ??= ReadCompilerPremium();
            if (line == AiResearchLine.OperatingSystem && systemBusiness) opportunity += 1;
            if (line == AiResearchLine.Software && softwareBusiness) opportunity += 1;
            bool eligible = historical is not int first || GameMonth >= first;
            var candidate = new AiResearchCandidate(id, direction, line, window, historical, competitorReleased,
                funded && staffed, eligible, forecast > 0, (opportunity + forecast) * (double)(cash / (cash + Math.Max(1m, budget))))
                { HistoricalEntry = historical.HasValue, StaffingShortfall = funded && !staffed };
            return new(candidate, domain, budget, () => eligible && RivalResearchAvailableCash(studio) >= budget &&
                RivalResearchCanContribute(kind, RivalResearchRoster(studio, domain).Where(p => F19Work(p).Course == null).ToArray())
                    ? start() : null);
        }

#if DEBUG
        setup?.Dispose();
        using var languages = MeasureDriverResearchStage("Rival.Research.Options.LanguageAndBackend");
#endif
        if (EcoCanResearch(studio, EmpireKind.Compiler))
        {
        const string compiler = "compiler";
        if (!firstLanguagesOnly && !InUse(compiler) && !Completed(compiler) && CanResearchCompiler(studio) && TechRoadmap.Route(compiler) is { } route)
        {
            // Roadmap trial length at the existing tool/engine reference team size; a planning estimate.
            decimal work = (decimal)route.Months * FixF07Economy.Rules.ReferenceStaff;
            yield return Option(compiler, compiler, AiResearchLine.Language, RivalProductKind.Compiler,
                0, null, TechAvailability.IsLanguageAvailable("ASM"), work, 0m,
                () => CanResearchCompiler(studio) ? Project(RivalProductKind.Compiler, compiler, compiler, work) : null);
        }

        if (firstLanguagesOnly)
        {
        var languageCrew = RivalResearchRoster(studio, TalentMarketDomain.Languages);
        foreach (var language in SharedRivalLanguagePool(history))
        {
            string direction = "language/" + language.Id;
            if (InUse(direction) || Completed(direction) || language.PersonYears is not > 0m ||
                TechAvailability.IsLanguageAvailable(language.Id) || _rivalProductResearch.Active.Any(p =>
                    p.Kind == RivalProductKind.HistoricalLanguage && p.Id == language.Id)) continue;
            var plan = CatalogLanguagePlan(language, languageCrew);
            if (missingType.HasValue && plan.Primary != missingType.Value) continue;
            if (!LanguageResearch.TryQuoteLanguage(plan, companyId, year, GameMonth % 12 + 1, out _, out var years)) continue;
            yield return Option(direction, direction, AiResearchLine.Language, RivalProductKind.Language,
                0, null, false, LanguageResearchNumbers.PersonMonths(years), 0m,
                () => LanguageResearch.TryStartLanguage(plan, companyId, year, GameMonth % 12 + 1, out var project)
                    ? Project(RivalProductKind.Language, project.Id, direction, project.RequiredPersonMonths) : null);
        }

        bool CanDesignLanguage() => TechParty(studio) is { } party && WorldTechnology.CanUseAt(party, "compiler", GameMonth);
        if (year >= 1960 && CanDesignLanguage())
        {
            var designers = languageCrew.Where(p => p.F19Work?.Course == null).ToArray();
            decimal wage = designers.Length == 0 ? (decimal)RivalRegionalStartingPay(studio) : designers.Average(p => (decimal)p.Salary);
            decimal monthly = LanguageResearchNumbers.PersonMonthCost(wage);
            int skill = designers.Length == 0 ? 0 : Math.Max(0, designers.Max(p => F19RivalAbility(p, RivalProductKind.Language)));
            decimal strength = skill / (skill + (decimal)Math.Max(1, FixF11Balance.Current.MentorLevel));
            var (launch, audience) = RivalLanguageLaunch(studio, companyId, installedMarket);
            bool platform = systemBusiness || firm?.Type is "platform" or "silicon";
            LanguageOrientation[] orientations = platform
                ? [LanguageOrientation.System, LanguageOrientation.MemorySafe, LanguageOrientation.ObjectOriented]
                : firm?.Type == "toys" ? [LanguageOrientation.Teaching, LanguageOrientation.Scripting]
                : softwareBusiness ? [LanguageOrientation.Business, LanguageOrientation.ObjectOriented, LanguageOrientation.Functional]
                : [LanguageOrientation.Scripting, LanguageOrientation.Teaching, LanguageOrientation.Business];
            if (missingType is { } target) orientations = new[] { target }.Concat(orientations.Where(o => o != target)).ToArray();
            for (int i = 0; i < (missingType.HasValue ? 1 : orientations.Length); i++)
            {
                var primary = orientations[i];
                string direction = "language/custom/" + primary;
                if (InUse("language/custom") || InUse(direction) || Completed(direction) ||
                    LanguageResearch.Supplement.PublishedLanguages.Any(p => p.CompanyId == companyId && p.Plan?.Primary == primary)) continue;
                var proposal = new LanguageResearchPlan {
                    // Quotes only need a nonempty name. Reserve the final name if this project starts.
                    Name = direction,
                    Primary = primary, InitialSystemId = launch,
                    Secondary = designers.Length > 1 ? orientations[(i + 1) % orientations.Length] : null
                };
                var basis = B06LanguageQuality.B06Design(proposal, year).Quality;
                decimal Aim(decimal value, bool emphasis) => decimal.Round(value + (100m - value) * strength * (emphasis ? .6m : .2m), 2);
                var quality = new LanguageResearchQuality(Aim(basis.Performance, platform), Aim(basis.EaseOfUse, !platform),
                    Aim(basis.Reliability, audience > 0 || primary is LanguageOrientation.MemorySafe or LanguageOrientation.Business),
                    Aim(basis.Tooling, compilerBusiness || softwareBusiness));
                // Larger releases must fit a three-year team workload as well as the funded quote.
                int top = audience > 0 && compilerBusiness ? 2 : 1;
                for (int level = top; level >= 0; level--)
                {
                    var plan = proposal with { Tier = (LanguageResearchTier)level, Quality = quality };
                    if (!LanguageResearch.TryQuoteLanguage(plan, companyId, year, GameMonth % 12 + 1, out _, out var effort)) continue;
                    decimal work = LanguageResearchNumbers.PersonMonths(effort);
                    if (level > 0 && (work > designers.Length * 36m || work * monthly > cash)) continue;
                    if (level == 0 && work * monthly > cash) {
                        plan = proposal with { Secondary = null };
                        if (!LanguageResearch.TryQuoteLanguage(plan, companyId, year, GameMonth % 12 + 1, out _, out effort)) continue;
                        work = LanguageResearchNumbers.PersonMonths(effort);
                    }
                    yield return Option(direction, direction, AiResearchLine.Language, RivalProductKind.Language,
                        Window(1960), null, false, work, 0m,
                        () => CanDesignLanguage() && LanguageResearch.TryStartLanguage(
                                plan with { Name = RivalFictionalLanguageName(companyId, direction, year, primary) },
                                companyId, year, GameMonth % 12 + 1, out var project)
                            ? Project(RivalProductKind.Language, project.Id, direction, project.RequiredPersonMonths) : null,
                        opportunity: (1d + (audience > 0 ? .25 : 0)) / (i + 1));
                    break;
                }
            }
        }

        yield break;
        }
        foreach (var language in LanguageResearch.Supplement.PublishedLanguages.Where(p => p.CompanyId == companyId))
        foreach (var (plan, work) in LanguageToolOptions(companyId, language.LanguageId, year))
        {
            string direction = FormattableString.Invariant($"language-tool/{language.LanguageId}/{plan.Component}/{plan.TargetSystemId}{(plan.Enhancement ? "/upgrade" : "")}");
            if (Completed(direction) || InUse(direction)) continue;
            int launched = Window(language.CompletedYear) + language.CompletedMonth - 1;
            bool firstPort = plan.Component == LanguageToolComponent.PortBackend &&
                !LanguageResearch.Supplement.HasCompletedTool(language.LanguageId, LanguageToolComponent.PortBackend) &&
                !active.Any(p => p.DirectionId.StartsWith($"language-tool/{language.LanguageId}/PortBackend/", StringComparison.Ordinal));
            yield return Option(direction, direction, AiResearchLine.Language, RivalProductKind.Language,
                launched, null, HasOutsideLanguage(), work, 0m,
                () => LanguageResearch.TryStartTool(plan, companyId, year, GameMonth % 12 + 1, out var project)
                    ? Project(RivalProductKind.Language, project.Id, direction, project.RequiredPersonMonths) : null,
                firstPort ? 1.15 : 1);
        }

        foreach (var (languageId, isa, years) in IsaBackendOptions(companyId, monthlyBackends?.Value))
        {
            string isaId = isa.Id;
            string direction = FormattableString.Invariant($"backend/{languageId.Length}:{languageId}/{isaId}");
            yield return Option(direction, direction, AiResearchLine.Language, RivalProductKind.Language,
                isa.PublicationMonth, null, isa.Owner != RivalTechCompany(studio.Name), years * 12m, 0m,
                () => TryStartIsaBackend(companyId, languageId, isaId, out var project)
                    ? Project(RivalProductKind.Language, project.Id, direction, project.RequiredPersonMonths) : null);
        }

        }
#if DEBUG
        languages?.Dispose();
#endif
        if (firstLanguagesOnly) yield break;
        if (EcoCanResearch(studio, EmpireKind.OS) || EcoCanResearch(studio, EmpireKind.Hardware))
        {
        var makerType = firm?.Type switch
        {
            "platform" => OsMakerPersonality.Platform, "silicon" => OsMakerPersonality.Technology,
            "toys" => OsMakerPersonality.Content, _ => OsMakerPersonality.Other
        };
#if DEBUG
        using var drivers = MeasureDriverResearchStage("Rival.Research.Options.Driver");
#endif
        var catalog = Industry.HardwareVenturePreparations.Count == 0 && HardwareDevelopment.Systems.Count == 0
            ? driverCatalog : null;
        if (catalog == null) driverCatalog?.Invalidate();
        double? systemsProposalWage = null;
        double ReadSystemsProposalWage()
        {
            var staff = RivalResearchRoster(studio, TalentMarketDomain.Systems);
            return staff.Length > 0 ? staff.Average(person => (double)person.Salary) : RivalRegionalStartingPay(studio);
        }
        RivalOsDemand osDemand = null;
        RivalOsDemand Demand() => osDemand ??= ReadRivalOsDemand(installedMarket);
        OsProduct[] osPortfolio = null;
        OsProduct[] OsPortfolio() => osPortfolio ??= OsProjects.Products.Where(product => product.CompanyId == companyId).ToArray();
        decimal? osSupportReserve = null;
        decimal OsSupportReserve() => osSupportReserve ??= RivalOsSupportReserve(OsPortfolio(), GameMonth, FixF12OsRules.Balance.RivalFundingMonths);
        foreach (var driver in DriverResearchOptions(companyId, makerType, catalog))
        {
            string direction = DriverResearchId(driver);
            if (InUse(direction) || Completed(direction) || driver.Source == OsDriverSource.HardwareMaker &&
                RivalDraw(MarketRivals.Seed, GameMonth, companyId + "/" + direction, 1_000_000) >= 1_000_000 * driver.Interest) continue;
            if (driver.Version.ScheduledSupportEndMonth.HasValue) continue;
            if (driver.Version.Design != null &&
                (!RivalOsDriverLanguageReady(companyId, driver) || driver.Source == OsDriverSource.SystemAuthor &&
                    driver.Model.OwnerId != companyId && Demand().Devices(driver.Model.Id) < 1)) continue;
            double wage = TechReferencePath ? ReadSystemsProposalWage() : systemsProposalWage ??= ReadSystemsProposalWage();
            yield return Option(direction, direction, AiResearchLine.OperatingSystem, RivalProductKind.Driver,
                driver.Version.ReleasedMonth, null, driver.System.CompanyId != companyId || driver.Model.OwnerId != companyId,
                (decimal)driver.PersonYears * 12m, OsSupportReserve(),
                () => (driver.Version.Design == null || RivalOsDriverLanguageReady(companyId, driver)) &&
                    StartDriverResearch(companyId, driver, wage) is { } id
                    ? Project(RivalProductKind.Driver, id, direction, (decimal)driver.PersonYears * 12m) : null, driver.Interest);
        }

#if DEBUG
        drivers?.Dispose();
        using var systems = MeasureDriverResearchStage("Rival.Research.Options.OS");
#endif
#if DEBUG
        using var osTargets = MeasureDriverResearchStage("Rival.Research.OS.Targets");
#endif
        var hardwareTargets = RivalOsHardwareTargets(studio, firm).ToArray();
        {
#if DEBUG
        osTargets?.Dispose();
        using var osRoster = MeasureDriverResearchStage("Rival.Research.OS.Roster");
#endif
            var portfolio = OsPortfolio();
            var systemsRoster = RivalResearchRoster(studio, TalentMarketDomain.Systems).Where(person => person.F19Work?.Course == null).ToArray();
            decimal wage = systemsRoster.Length > 0 ? systemsRoster.Average(person => (decimal)person.Salary) : (decimal)RivalRegionalStartingPay(studio);
            double proposalWage = (double)wage;
            decimal supportReserve = OsSupportReserve();
#if DEBUG
            bool witness = string.Equals(Godot.OS.GetEnvironment("ECO_RESEARCH_WITNESS"), companyId, StringComparison.Ordinal);
            bool activeOs = active.Any(p => p.Kind == RivalProductKind.OperatingSystem);
            if (witness) EcoTechObserve(GameMonth, new { kind = "research_witness_os_entry", companyId, month = GameMonth,
                systemBusiness, cash, portfolio = portfolio.Length, activeOs, wage,
                staff = systemsRoster.Select(p => new { p.Id, p.Contract, p.Salary, p.Ability,
                    F19Work(p).Course, F19Work(p).ResearchMonth }).ToArray() });
#endif
            bool osResearch = EcoCanResearch(studio, EmpireKind.OS);
            string plannedPort = null;
            if (osResearch && cash > supportReserve && systemsRoster.Length > 0 &&
                !active.Any(project => DomainFor(project.Kind) == TalentMarketDomain.Systems) &&
                RivalOsCapacity(systemsRoster) > RivalOsMaintenanceWork(portfolio, GameMonth + 1))
            foreach (var system in portfolio.OrderBy(p => p.Id, StringComparer.Ordinal))
            {
                if (system.LatestVersion is not { } current) continue;
                string direction = FormattableString.Invariant($"os/major/{system.Id}/{current.Major + 1}");
                if (InUse(direction) || OsProjects.FollowUps.Any(work => work.ProductId == system.Id && work.Kind == OsWorkKind.MajorVersion)) continue;
                if (QuoteRivalOsMajor(studio, companyId, firm, system, current, direction, year, cash, wage,
                    systemsRoster, supportReserve, Demand()) is not { } quote) continue;
                if (quote.Proposal.NewHardware is { } port && firm != null &&
                    firm.Manufacturing?.Models.Find(model => model.Id == firm.ModelQuarter + 1) is { } flagship &&
                    RivalRegionalModel(firm, flagship) == port.Id) plannedPort = port.Id;
                yield return Option(direction, direction, AiResearchLine.OperatingSystem, RivalProductKind.OsMajor,
                    current.ReleasedMonth, null, HasOutsideOs(), quote.Work, quote.Reserve,
                    () => EcoCanResearch(studio, EmpireKind.OS) && system.LatestVersion == current &&
                        !OsProjects.FollowUps.Any(work => work.CompanyId == companyId && work.Kind == OsWorkKind.MajorVersion) &&
                        OsProjects.TryStartMajorVersion(companyId, system.Id, direction, quote.Proposal,
                            (language, isa) => OsLanguageSupportsIsa(companyId, language, isa))
                            ? Project(RivalProductKind.OsMajor, direction, direction, quote.Work) : null, quote.Opportunity);
            }
#if DEBUG
        osRoster?.Dispose();
        using var osDesktop = MeasureDriverResearchStage("Rival.Research.OS.Desktop");
#endif
            // A software house need not own a factory. Only quote a real, unlocked desktop fleet.
            if (systemBusiness && cash > 0 && portfolio.Length == 0 &&
                !active.Any(p => p.Kind == RivalProductKind.OperatingSystem))
            {
                string origin = StudioOfficeRegion(studio) ?? HomeRegion;
                string outlet = B04SoftwareChannelOwner(studio);
#if DEBUG
                int desktopRows = 0, bareRows = 0, identifiedRows = 0, channelRows = 0, viablePools = 0;
#endif
                var openByRegion = new Dictionary<string, bool>(StringComparer.Ordinal);
                // Witness diagnostics still count the unfiltered source rows.
                bool prefiltered = bareDesktops != null
#if DEBUG
                    && !witness
#endif
                    ;
                IEnumerable<IndustryHardwareSystemSale> rows = prefiltered
                    ? (outlet == null ? Array.Empty<IndustryHardwareSystemSale>() : bareDesktops.Value)
                    : HardwareDevelopment.HardwareSystemSales;
                var pools = rows
                    .Where(row => {
                        if (!prefiltered)
                        {
                            if (row.Form != IndustryDevice.Desktop) return false;
#if DEBUG
                            if (witness) desktopRows++;
#endif
                            if (!BareOsStock(row, GameMonth).HasValue) return false;
#if DEBUG
                            if (witness) bareRows++;
#endif
                            if (string.IsNullOrEmpty(row.HardwareId) || outlet == null) return false;
#if DEBUG
                            if (witness) identifiedRows++;
#endif
                        }
                        bool open;
                        if (row.Region == null || !openByRegion.TryGetValue(row.Region, out open))
                        {
                            open = MarketChannelOpen(outlet, MarketChannelKind.Software, row.Region, GameMonth, origin);
                            if (row.Region != null) openByRegion.Add(row.Region, open);
                        }
#if DEBUG
                        if (witness && open) channelRows++;
#endif
                        return open;
                    })
                    .GroupBy(row => FixF10HardwareRoot(row.HardwareId), StringComparer.Ordinal)
                    .Select(group => (Model: group.Key, Units: group.Sum(row => row.Units *
                         MarketDeviceLife.Retention(MarketForm(row.Form), 0, GameMonth - row.Month))))
                    .Where(pool => pool.Units >= 1).OrderByDescending(pool => pool.Units).ThenBy(pool => pool.Model, StringComparer.Ordinal);
                foreach (var pool in pools)
                {
#if DEBUG
                    if (witness) viablePools++;
                    void OsWitness(string reason) {
                        if (witness) EcoTechObserve(GameMonth, new { kind = "research_witness_os_pool", companyId,
                            month = GameMonth, origin, pool.Model, pool.Units, reason });
                    }
#endif
                    var board = OsHardwareBlueprint(pool.Model);
                    if (board == null || board.FirmwareLock || board.Workstation ||
                        OsTargetFromBlueprint(pool.Model, board) is not { Kind: OsHardwareKind.HomeComputer } desktop) {
#if DEBUG
                        OsWitness(board == null ? "blueprint" : board.FirmwareLock ? "firmware_lock" : board.Workstation ? "workstation" : "target");
#endif
                        continue;
                    }
                    string retailDirection = "os/independent/" + desktop.Id;
                    if (Completed(retailDirection)) {
#if DEBUG
                        OsWitness("already_completed");
#endif
                        continue;
                    }
                    var proposals = RivalDesignedOsProposals(companyId, proposalWage,
                        FormattableString.Invariant($"ai-independent/{companyId}/{GameMonth}"), desktop,
                        RivalCustomOsArchitecture(desktop), RivalProductName(studio, Loc.Tr("industry.tab.os")), OsLicensePolicy.Retail);
                    bool selected = false;
                    foreach (var offer in proposals)
                    {
                        if (!TryQuoteOsProject(companyId, offer, out var estimate)) continue;
                        decimal work = (decimal)estimate.RequiredPersonYears * 12m;
                        decimal reserve = RivalNewOsMaintenanceReserve(estimate);
                        decimal cost = work * LanguageResearchNumbers.PersonMonthCost(wage) + reserve;
                        bool viableRetail = IndependentOsMarket(pool.Units, offer.License.UnitFee, cost, cash);
#if DEBUG
                        EcoTechObserve(GameMonth, new { kind = "quote", month = GameMonth, companyId, origin, pool.Model, pool.Units,
                            offer.Id, offer.License.UnitFee, cost, cash, viableRetail, staff = systemsRoster.Length });
#endif
                        if (!viableRetail) continue;
                        yield return Option(retailDirection, retailDirection, AiResearchLine.OperatingSystem, RivalProductKind.OperatingSystem,
                            0, null, HasOutsideOs(), work, reserve, () => StartOs(offer, retailDirection, false));
                        selected = true;
                        break;
                    }
                    if (selected) break;
#if DEBUG
                    OsWitness("no_feasible_funded_design");
#endif
                }
#if DEBUG
                if (witness) EcoTechObserve(GameMonth, new { kind = "research_witness_os_fleet", companyId, month = GameMonth,
                    origin, outlet, desktopRows, bareRows, identifiedRows, channelRows, viablePools });
#endif
            }
#if DEBUG
        osDesktop?.Dispose();
        using var osNative = MeasureDriverResearchStage("Rival.Research.OS.Native");
#endif
            if (firm?.Manufacturing?.Models.Find(model => model.Id == firm.ModelQuarter + 1) is { } nativeModel &&
                !firm.AcquiredPlayerHardware && PopulationDeviceMaker(firm) &&
                !active.Any(p => p.DirectionId.StartsWith("os/custom/", StringComparison.Ordinal)) &&
                hardwareTargets.FirstOrDefault(target => target.Id != plannedPort && target.Id == RivalRegionalModel(firm, nativeModel) &&
                    !portfolio.Any(os => os.LatestVersion is { } version && os.HasReadyHardwareTarget(target.Id, version.Major))) is { } nativeTarget)
            {
                string direction = "os/custom/" + nativeTarget.Id;
                bool console = ConsoleDevice(nativeModel.Blueprint.Form);
                string name = RivalProductName(studio, Loc.Tr("industry.tab.os")) + " " + (portfolio.Length + 1);
                var architecture = RivalCustomOsArchitecture(nativeTarget);
                OsProjectProposal proposal = null;
                RivalNativeOsInvestment investment = default;
                decimal projectCash = Math.Max(0m, cash - supportReserve);
                if (projectCash > 0)
                {
                    Evaluate(OsLicensePolicy.FirstPartyPreinstall, FormattableString.Invariant($"ai-os/{companyId}/{GameMonth}"));
                    if (!console && portfolio.Length == 0)
                        Evaluate(OsLicensePolicy.Retail, FormattableString.Invariant($"ai-retail-os/{companyId}/{GameMonth}"));
                }
                if (proposal != null)
                    yield return Option(direction, direction, AiResearchLine.OperatingSystem, RivalProductKind.OperatingSystem,
                        0, null, HasOutsideOs(), investment.Work, supportReserve + investment.ReserveBeyondWork,
                        () => StartOs(proposal, direction, false), investment.Opportunity) with {
                            NativeHire = remaining => TryQuoteRivalNativeOsInvestment(studio, firm, nativeModel,
                                proposal, year, Math.Max(0m, remaining - supportReserve), out var refreshed) ? refreshed.Hire : null
                        };
                // A qualified console needs a native runtime before the first sale can produce a retail history.
                else if (projectCash > 0 && console && nativeModel.ShippedUnits == 0 && nativeModel.Blueprint.Preload == null &&
                    nativeModel.RespinDue <= 0 && RivalCatalogMaskReady(firm, nativeModel.Blueprint))
                {
                    foreach (var runtime in RivalDesignedOsProposals(companyId, proposalWage,
                        FormattableString.Invariant($"ai-os/{companyId}/{GameMonth}"), nativeTarget, architecture, name, OsLicensePolicy.FirstPartyPreinstall))
                    {
                        if (!TryQuoteOsProject(companyId, runtime, out var launch)) continue;
                        decimal work = (decimal)launch.RequiredPersonYears * 12m;
                        decimal reserve = RivalNewOsMaintenanceReserve(launch);
                        if (projectCash < work * LanguageResearchNumbers.PersonMonthCost(wage) + reserve) continue;
                        yield return Option(direction, direction, AiResearchLine.OperatingSystem, RivalProductKind.OperatingSystem,
                            0, null, HasOutsideOs(), work, supportReserve + reserve, () => StartOs(runtime, direction, false));
                        break;
                    }
                }

                void Evaluate(OsLicensePolicy policy, string id)
                {
                    foreach (var candidate in RivalDesignedOsProposals(companyId, proposalWage, id, nativeTarget, architecture, name, policy))
                    {
                        if (!TryQuoteRivalNativeOsInvestment(studio, firm, nativeModel, candidate, year, projectCash, out var quote) ||
                            !PreferRivalRetailOs(proposal != null, investment, true, quote)) continue;
                        proposal = candidate;
                        investment = quote;
                    }
                }
            }
#if DEBUG
        osNative?.Dispose();
        using var osHistorical = MeasureDriverResearchStage("Rival.Research.OS.Historical");
#endif
            IEnumerable<TechHistorySystem> systemsToCheck = historicalSystems == null ? history.Systems : historicalSystems.Value;
            foreach (var system in systemsToCheck)
            {
                if (historicalSystems == null && FindOsHistory(system.Id) == null ||
                    TechAvailability.IsSystemAvailable(system.Id) || OsProjects.Projects.Any(p =>
                        p.HistoricalId == system.Id && p.Status != OsProjectStatus.Cancelled)) continue;
                var architecture = HistoricalOsArchitecture(system);
                var target = hardwareTargets.FirstOrDefault(target => MatchesRivalHistoricalTarget(system, target, architecture) &&
                    FixF12OsRules.HardwareShortfall(architecture, false, target) == 0) ??
                    HistoricalOsReferenceTarget(system.Id);
                if (target == null) continue;
#if DEBUG
                using var stepPropose = MeasureDriverResearchStage("Rival.Research.OS.Propose");
#endif
                string direction = "os/" + system.Id;
                var proposal = RivalOsProposal(proposalWage, system.Id, system.Id, target, architecture, Loc.Tr(system.NameKey),
                    RivalHistoricalOsLicensePolicy(system));
#if DEBUG
                stepPropose?.Dispose();
                using var stepValidate = MeasureDriverResearchStage("Rival.Research.OS.Validate");
#endif
                if (!HistoricalOsProposalReady(proposal) || !OsProjects.TryQuoteRelease(companyId, proposal, year, out var projection, FindOsHistory, TechAvailability.IsSystemAvailable)) continue;
#if DEBUG
                stepValidate?.Dispose();
                using var stepOption = MeasureDriverResearchStage("Rival.Research.OS.Option");
#endif
                yield return Option(direction, direction, AiResearchLine.OperatingSystem, RivalProductKind.OperatingSystem,
                    0, null, HasOutsideOs(), (decimal)projection.RequiredPersonYears * 12m,
                    supportReserve + RivalNewOsMaintenanceReserve(projection), () => StartOs(proposal, direction, true));
            }
        }

        }
        if (EcoCanResearch(studio, EmpireKind.Software))
        {
        if (!active.Any(p => p.Kind == RivalProductKind.Software) && !RivalSoftwareMaintaining(companyId) && QuoteRivalSoftware(studio, companyId, year, cash, installedMarket) is { } softwareQuote)
        {
            var software = softwareQuote.Plan;
            var category = (SoftwareCategory)software.Genre;
            string softwareDirection = FormattableString.Invariant($"software/{category}/{GameMonth}");
            bool follow = SoftwareMarketCatalog().Any(product => product.Release.Plan.Genre == software.Genre &&
                RivalSoftwareOwner(product.Release) != studio);
            yield return Option(softwareDirection, softwareDirection, AiResearchLine.Software, RivalProductKind.Software,
                0, null, follow, softwareQuote.Work, softwareQuote.DeploymentCost,
                () => PrepareRivalSoftware(studio, companyId, software) ?
                    Project(RivalProductKind.Software, software.DesktopId, softwareDirection, softwareQuote.Work, software: software) : null);
        }

#if DEBUG
        using var tools = MeasureDriverResearchStage("Rival.Research.Options.SoftwareTools");
#endif
        using var toolTiming = BeginRivalToolPlanTiming();
        var toolLookups = CreateRivalToolPlanLookups(studio, companyId, year);
        var toolMarket = toolLookups != null && ReuseSoftwareQuoteSetup() && IsSoftwareSpecialist(studio) && MarketOwner(studio.Name) != null
            ? new DmFirmToolMarket(this, studio) : null;
        const string systemToolsDirection = "software/system-tools";
        foreach (var (category, softwareDirection) in new[] { (SoftwareCategory.SystemTools, systemToolsDirection),
            (SoftwareCategory.DeveloperTools, "software/developer-tools") })
        {
            if (Completed(softwareDirection) || InUse(softwareDirection) ||
                category == SoftwareCategory.SystemTools && Industry.F05SoftwarePorts.Any(port => port.Vendor == companyId) ||
                RivalSoftwarePlan(studio, companyId, year, category, installedMarket, lookups: toolLookups, timing: toolTiming, toolMarket: toolMarket) is not { } software) continue;
            decimal work = (decimal)(Enumerable.Range(0, 3).Average(stage => SoftwareProductLine.BaseProjectDays(software, stage)) /
                _calendar.MonthLength(GameMonth) * software.ProductLine.MainProjectWorkMultiplier);
            var quote = TimeRivalToolPlan(toolTiming, "ToolQuote", () => F11SoftwareToolQuote(companyId, software.ProductLine));
            if (!quote.Allowed) continue;
            var line = software.ProductLine;
            var engine = category == SoftwareCategory.SystemTools ? TimeRivalToolPlan(toolTiming, "Engine", () => QuoteRivalEngine(studio, companyId,
                line.Targets[0].SystemId, line.LanguageId,
                work * Math.Max(1m, (decimal)RivalRegionalStartingPay(studio)))) : null;
            var deployment = TimeRivalToolPlan(toolTiming, "Deployment", () =>
                toolMarket?.Deployment(companyId, line.Targets[0], cash) ??
                B05PreviewSoftwareDeployment(companyId, line.Targets[0], SoftwareTrainingPayroll(studio), cash, studio));
            decimal costs = quote.Cost + (engine?.Upfront ?? 0) + deployment.Cost;
            if (!deployment.CanDeploy || !F11CanPay(companyId, costs)) continue;
            bool follow = _rivalProductResearch.SoftwareLibrary.Any(product => product.CompanyId != companyId && product.Release.Plan.Genre == (int)category) ||
                _software.Library.Any(release => release.Plan.Genre == (int)category);
            yield return Option(softwareDirection, softwareDirection, AiResearchLine.Software, RivalProductKind.Software,
                0, null, follow, work, costs,
                () =>
                {
                    if (!F11CanPay(companyId, costs) || !PrepareRivalSoftware(studio, companyId, software)) return null;
                    if (engine != null)
                    {
                        line.F07EngineDeal = TryBuyRivalEngine(studio, engine);
                        if (line.F07EngineDeal == null) return null;
                        line.EngineId = engine.Offer.Id;
                        line.EngineVersionId = engine.Offer.Version;
                    }
                    return F11Pay(companyId, quote.Cost)
                        ? Project(RivalProductKind.Software, software.DesktopId, softwareDirection, work, software: software) : null;
                });
        }

        const string customSoftware = "software/custom/system-tools";
        // This legacy offer has no identified payer or escrow. Software specialists do not count it as funded demand.
        if (!IsSoftwareSpecialist(studio) && !InUse(systemToolsDirection) && !InUse(customSoftware) &&
            RivalSoftwarePlan(studio, companyId, year, SoftwareCategory.SystemTools, installedMarket, lookups: toolLookups, timing: toolTiming, toolMarket: toolMarket) is { } custom &&
            PrepareF09RivalCustomOrder(custom, StudioOfficeRegion(studio) ?? HomeRegion) is { } tender)
        {
            decimal work = (decimal)(Enumerable.Range(0, 3).Average(stage => SoftwareProductLine.BaseProjectDays(custom, stage)) /
                _calendar.MonthLength(GameMonth) * custom.ProductLine.MainProjectWorkMultiplier);
            var deployment = TimeRivalToolPlan(toolTiming, "Deployment", () =>
                B05PreviewSoftwareDeployment(companyId, custom.ProductLine.Targets[0], SoftwareTrainingPayroll(studio), cash, studio));
            decimal costs = deployment.Cost + tender.Bond + FixF09SoftwareBusiness.CustomMilestones(tender).Sum(stage => stage.DeliveryCost);
            if (deployment.CanDeploy) yield return Option(tender.Id, customSoftware, AiResearchLine.Software, RivalProductKind.Software,
                0, null, true, work, costs,
                () => F11CanPay(companyId, costs) && PrepareRivalSoftware(studio, companyId, custom) && AttachF09CustomOrder(custom, tender, amount => TrySpendRivalResearch(studio, amount, tender.Id))
                    ? Project(RivalProductKind.Software, custom.DesktopId, customSoftware, work, software: custom) : null);
        }

        const string suiteDirection = "software/development-suite";
        if (!Completed(suiteDirection) && !InUse(suiteDirection) && RivalSoftwarePlan(studio, companyId, year, SoftwareCategory.DeveloperTools,
            installedMarket, suite: true, lookups: toolLookups, timing: toolTiming, toolMarket: toolMarket) is { } suite)
        {
            var quote = TimeRivalToolPlan(toolTiming, "ToolQuote", () => F11SoftwareToolQuote(companyId, suite.ProductLine));
            decimal work = (decimal)(Enumerable.Range(0, 3).Average(stage => SoftwareProductLine.BaseProjectDays(suite, stage)) /
                _calendar.MonthLength(GameMonth) * suite.ProductLine.MainProjectWorkMultiplier);
            var deployment = TimeRivalToolPlan(toolTiming, "Deployment", () =>
                toolMarket?.Deployment(companyId, suite.ProductLine.Targets[0], cash) ??
                B05PreviewSoftwareDeployment(companyId, suite.ProductLine.Targets[0], SoftwareTrainingPayroll(studio), cash, studio));
            decimal costs = quote.Cost + deployment.Cost;
            if (deployment.CanDeploy && quote.Allowed && F11CanPay(companyId, costs))
                yield return Option(suiteDirection, suiteDirection, AiResearchLine.Software, RivalProductKind.Software,
                    0, null, false, work, costs,
                    () => F11CanPay(companyId, costs) && PrepareRivalSoftware(studio, companyId, suite) && F11Pay(companyId, quote.Cost) ? Project(RivalProductKind.Software, suite.DesktopId, suiteDirection, work, software: suite) : null);
        }

        }
#if DEBUG
        using var chips = MeasureDriverResearchStage("Rival.Research.Options.Chip");
#endif
        if (EcoCanResearch(studio, EmpireKind.Hardware) && firm != null && PopulationDeviceMaker(firm) && WorldTechnology.IsAvailable("asic") &&
            WorldTechnology.CanUse(RivalTechCompany(studio.Name), "asic") && !active.Any(project => project.Kind == RivalProductKind.Chip))
        {
            foreach (var (proposal, direction, opportunity) in RivalChipResearchOptions(studio, firm)) {
                if (Completed(direction) || InUse(direction)) continue;
                var alternate = SelectRivalChipIp(proposal, studio);
                var spec = alternate.Spec ?? proposal;
                decimal work = (decimal)new IndustryChipProject { Spec = spec }.DesignPersonYears * 12m;
                bool follow = HardwareDevelopment.Chips.Any(p => p.Spec.OwnerId != spec.OwnerId && p.PublishedMonth.HasValue && p.Spec.Kind == spec.Kind) ||
                    MarketRivals.Firms.Any(other => other != firm && other.ShippedModels.Count > 0);
                yield return Option(spec.Id, direction, AiResearchLine.Hardware, RivalProductKind.Chip,
                    Window(1960), null, follow, work, (decimal)(IndustryHardwareDevelopmentState.MaskCost(spec.Process) + (alternate.Contract?.Upfront ?? 0)),
                    () => StartRivalHardwareChip(spec, alternate.Contract) is { } chip
                        ? Project(RivalProductKind.Chip, chip.Id, direction, work) : null, opportunity);
            }
        }

        RivalProductResearchProject StartOs(OsProjectProposal proposal, string direction, bool historical) =>
            TryStartOsProject(companyId, proposal, out var project)
                ? Project(RivalProductKind.OperatingSystem, project.Id, direction, (decimal)project.RequiredPersonYears * 12m, historical) : null;
    }

    internal static bool IndependentOsMarket(double retainedUnits, double fee, decimal cost, decimal cash) =>
        retainedUnits >= 1 && fee > 0 && cost > 0 && cash >= cost && Math.Floor(retainedUnits) * fee >= (double)cost;

    private static string RivalProductName(AIStudio studio, string line) => studio.Name + " " + line;

    private static bool MatchesRivalHistoricalTarget(TechHistorySystem system, OsHardwareTarget target, OsArchitecture architecture)
    {
        if (architecture is OsArchitecture.TimeSharing && target.Kind != OsHardwareKind.ServerWorkstation) return false;
        if (system.Architecture is "cartridge" or "console_runtime" or "console_system")
            return target.Kind is OsHardwareKind.Console or OsHardwareKind.Handheld;
        if (system.Id is "IOS" or "AND") return target.Kind == OsHardwareKind.Phone;
        return target.Kind is OsHardwareKind.HomeComputer or OsHardwareKind.ServerWorkstation;
    }

    private IEnumerable<OsHardwareTarget> RivalOsHardwareTargets(AIStudio studio, IndustryRivalFirm firm)
    {
        if (firm != null && !firm.AcquiredPlayerHardware) {
            // The native system can be funded alongside a qualified manufacturing run, not only after retail.
            var models = firm.Manufacturing?.Models.Where(model => !model.Retired && !model.Runout &&
                (model.ShippedUnits > 0 || model.Inventory > 0 || model.InTransit.Count > 0 ||
                 ConsoleDevice(model.Blueprint.Form) && model.RespinDue <= 0 && RivalCatalogMaskReady(firm, model.Blueprint)))
                .OrderByDescending(model => model.Id).ToArray() ?? [];
            foreach (var model in models)
                if (OsTargetFromBlueprint(RivalRegionalModel(firm, model), model.Blueprint) is { } target)
                    yield return target;
            foreach (var quarter in firm.ShippedModels.Keys.Where(quarter => models.All(model => model.Id != quarter + 1))
                .OrderByDescending(quarter => quarter))
                if (OsTargetFromBlueprint(RivalMarketModelId(firm.Name, quarter), RivalModelBlueprint(firm, quarter)) is { } target)
                    yield return target;
        }
        foreach (var model in Hardware.Products.Where(p => !p.Retired && p.ShippedUnits > 0).OrderByDescending(p => p.Id))
            if (OsTargetFromBlueprint(RivalHardwareId(model), model.Blueprint) is { } target)
                yield return target;
    }

#if DEBUG
    private OsProjectProposal RivalOsProposal(AIStudio studio, string id, string historicalId, OsHardwareTarget target,
        OsArchitecture architecture, string name, OsLicensePolicy policy)
    {
        var roster = RivalResearchRoster(studio, TalentMarketDomain.Systems);
        double wage = roster.Length == 0 ? RivalRegionalStartingPay(studio) : roster.Average(person => (double)person.Salary);
        return RivalOsProposal(wage, id, historicalId, target, architecture, name, policy);
    }
#endif

    private static OsProjectProposal RivalOsProposal(double wage, string id, string historicalId, OsHardwareTarget target,
        OsArchitecture architecture, string name, OsLicensePolicy policy)
    {
        return new OsProjectProposal
        {
            Id = id, HistoricalId = historicalId, Name = name, TargetHardware = target, Architecture = architecture,
            Scale = OsProjectScale.Small, CostPerPersonYear = OsProjectRules.CostPerPersonYear(wage),
            Quality = new(50, 50, 50, 50, 50),
            License = FixF12RivalOsPrices.LaunchLicense(policy, target.Kind)
        };
    }

    private SoftwareProject RivalSoftwarePlan(AIStudio studio, string companyId, int year, SoftwareCategory category,
        RivalResearchInstalledMarket installedMarket, bool suite = false, RivalToolPlanLookups lookups = null,
        RivalToolPlanTiming timing = null, DmFirmToolMarket toolMarket = null)
    {
        if (!EraSoftwareMode(SoftwareMode.Buyout) || !SoftwareCategoryReady(category)) return null;
        SoftwareProject best = null;
        double bestReturn = double.NegativeInfinity;
        string name = GameTitles.LimitName(RivalProductName(studio, Loc.Tr(SoftwareProductLine.CategoryKey(category))));
        var tool = suite ? SoftwareTool.IntegratedEnvironment :
            category == SoftwareCategory.DeveloperTools ? SoftwareTool.Debugger : SoftwareTool.None;
        bool reuseCandidate = lookups != null && ReuseSoftwareQuoteSetup();
        string owner = reuseCandidate && toolMarket == null ? MarketOwner(studio.Name) : null;
        string home = toolMarket == null ? null : StudioOfficeRegion(studio) ?? HomeRegion;
        if (owner != null) home = StudioOfficeRegion(studio) ?? HomeRegion;
        bool fullOperator = owner != null && !IsSoftwareSpecialist(studio);
        var permission = category == SoftwareCategory.SystemTools ? FixF10SoftwareBalance.Current.DefaultSystemPermission : 0;
        SoftwareProject scratch = null;
        installedMarket ??= new RivalResearchInstalledMarket(this, GameMonth);
        var routes = lookups?.Routes(installedMarket, timing) ?? RivalToolRoutes(timing)
            .Select(route => (Route: route, Quote: TimeRivalToolPlan(timing, "SDK", () => SoftwareSdkQuote(companyId, route, studio))))
            .Where(candidate => candidate.Quote.HasAccess || candidate.Quote.CanBuy);
        string[] orderedLanguages = null;
        foreach (var candidate in routes)
        {
            string system = candidate.Route.SystemId;
            if (HistoricalConsoleSdk(TechHistoryCatalog.Current.FindSystem(system))) continue;
            if (orderedLanguages == null || TechReferencePath) orderedLanguages = TimeRivalToolPlan(timing, "Languages",
                () => lookups?.Languages() ?? TechAvailability.AvailableLanguageIds
                .Where(id => F11LanguageEntitled(companyId, id))
                .OrderByDescending(id => ReadLanguageFit(id, year).Score(SoftwareCategory.DeveloperTools)).ThenBy(id => id, StringComparer.Ordinal).ToArray());
            foreach (string language in orderedLanguages)
            {
                bool allowed;
                using (new RivalToolPlanTimer(timing, "Rights"))
                    allowed = lookups?.CanUse(candidate.Route, language) ??
                        B06SoftwareCanUse(companyId, system, language, candidate.Route.MajorVersion);
                if (!allowed) continue;
                var plan = scratch ?? new SoftwareProject
                {
                    Name = name, Genre = (int)category, Year = year,
                    ProductLine = new SoftwareLinePlan { Tool = tool, RequiredSystemPermission = permission,
                        Targets = new() { candidate.Route } }
                };
                if (scratch != null)
                {
                    // The quote may change prices, channel, platform and ID even on a losing candidate.
                    plan.DesktopId = null;
                    plan.Platform = 0;
                    plan.Mode = SoftwareMode.Buyout;
                    plan.Price = 36;
                    plan.MonthlyPrice = 18;
                    plan.ProductLine.ChannelChoice = SoftwareChannelChoice.Automatic;
                    plan.ProductLine.Targets[0] = candidate.Route;
                }
                if (reuseCandidate) scratch = plan;
                int major = candidate.Route.MajorVersion;
                plan.ProductLine.LanguageId = language;
                plan.ProductLine.F11LanguageMajor = lookups?.LanguageMajor(language) ?? F11CompanyMajor(companyId, language);
                double expectedReturn;
                using (new RivalToolPlanTimer(timing, "Channels"))
                    expectedReturn = (toolMarket != null ? DmFirmChooseToolChannels(studio, plan, candidate.Route, home,
                            year, installedMarket, toolMarket) : fullOperator ?
                        RivalToolChannelValue(studio, plan, candidate.Route, year, owner, home, installedMarket) :
                        ChooseRivalSoftwareChannels(studio, plan, year, installedMarket)) - candidate.Quote.Due;
#if DEBUG
                RivalToolPlanSample?.Invoke($"candidate|{category}|{suite}|{system}|{major}|{language}|{expectedReturn:R}");
#endif
                if (expectedReturn <= bestReturn || SoftwareProductLine.ValidatePlan(plan, year) != null) continue;
                double? work;
                using (new RivalToolPlanTimer(timing, "Adaptation"))
                {
                    var target = lookups?.Target(system, language) ?? RivalToolAdaptationTarget(system, language, year);
                    work = lookups != null ? lookups.Adaptation(plan, candidate.Route, target) :
                        RivalToolAdaptationMonths(plan, new(target, major, FixF10OsPermission(candidate.Route)));
                }
                if (!work.HasValue) continue;
                plan.ProductLine.MainProjectWorkMultiplier = work.Value;
                plan.ProductLine.FormatId = "software/" + plan.DesktopId;
                best = plan;
                bestReturn = expectedReturn;
                scratch = null;
            }
        }
#if DEBUG
        if (RivalToolPlanSample is { } sample && best != null)
        {
            var line = best.ProductLine;
            sample($"winner|{category}|{suite}|{line.Targets[0].SystemId}|{line.Targets[0].MajorVersion}|{line.LanguageId}|{line.MainProjectWorkMultiplier:R}|{best.DesktopId}");
        }
#endif
        return best;
    }

    private double RivalToolChannelValue(AIStudio studio, SoftwareProject plan, SoftwareSystemSupport target,
        int year, string owner, string home, RivalResearchInstalledMarket market)
    {
        var install = market.Read(home, target);
        double visits = Math.Max(1, install.Active / 54 + install.New);
        double cycles = FixF08SoftwareTerms.Balance.AiSubscriptionCycles;
        decimal cash = SoftwareTradingCash(owner);
        bool found = false;
        double best = double.NegativeInfinity;
        var bestMode = plan.Mode;
        int bestPlatform = plan.Platform;
        SoftwareChannelChoice bestChoice = default;
        foreach (var mode in DmFirmPaidModes)
        {
            if (!EraSoftwareMode(mode)) continue;
            // Each legacy mode preview has its own lazy work ID, independent of the candidate.
            var commercial = plan.LaunchPreview(plan.LaunchDay);
            commercial.Mode = mode;
            for (int platform = 0; platform < 5; platform++)
            foreach (var choice in DmFirmChannelChoices)
            {
                var routes = PreviewSoftwareChannels(commercial, target, home, year, owner, choice, platform);
                if (routes.Count == 0) continue;
                long cost = B03SoftwareDistributionCost(routes, platform, year, studio);
                if (cost > cash) continue;
                double expected = visits * B03SoftwareChannelProceeds(commercial, routes, owner, cycles) - cost;
                // Match the stable sort: net descending, platform and channel ascending, then input mode order.
                if (found)
                {
                    int order = expected.CompareTo(best);
                    if (order < 0 || order == 0 && (platform > bestPlatform || platform == bestPlatform && choice >= bestChoice))
                        continue;
                }
                found = true;
                best = expected;
                bestMode = mode;
                bestPlatform = platform;
                bestChoice = choice;
            }
        }
        if (!found) return double.NegativeInfinity;
        plan.Platform = bestPlatform;
        plan.Mode = bestMode;
        plan.ProductLine.ChannelChoice = bestChoice;
        return best;
    }

    private bool RivalSoftwareCanUse(string companyId, string system, string language) =>
        B06SoftwareCanUse(companyId, system, language, null);

    private bool B06SoftwareCanUse(string companyId, string system, string language, int? major)
    {
        if (!TechAvailability.IsSystemAvailable(system) || !TechAvailability.IsLanguageAvailable(language)) return false;
        return RivalToolSystemAllowed(companyId, system, major, RivalToolSystemMarket(companyId)) &&
            F11LanguageAllowed(companyId, language);
    }

    private bool RivalResearchLicenseAllowed(string owner, PressureProductKind kind, string product, string companyId) =>
        owner == null || owner == companyId || Pressure.GetEffects(new(owner, kind, product), companyId, GameMonth,
            new(StudioOfficeRegion(PressureStudio(companyId)) ?? HomeRegion, MarketDeviceForm.Computer.ToString(),
                kind == PressureProductKind.Language ? "language" : "system")).CanLicense;
}
