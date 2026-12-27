#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class FirmSoftwareQuoteScenario : Node
{
    public override async void _Ready()
    {
        try
        {
            if (!SteamManager.QaIsolationActive || SteamManager.Initialized || DisplayServer.GetName() != "headless")
                throw new InvalidOperationException("Isolated headless QA is required");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.CustomSavePath = "";
            StudioSaveLibrary.ActivePath = null;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GD.Seed(701);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(701);
            game.Founder.HasCreated = true;
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.SetProcess(false);
            string mode = OS.GetCmdlineUserArgs().Single();
            if (mode is not ("fallback" or "hard-fallback" or "signing")) throw new ArgumentException("unknown quote fixture " + mode);
            game.RunFirmSoftwareQuoteScenario(mode);
            GetTree().Quit();
        }
        catch (Exception error) { GD.PrintErr("FIRM_SOFTWARE_QUOTE FAIL " + error); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    internal void RunFirmSoftwareQuoteScenario(string mode)
    {
        static void Require(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException(detail);
        }

        Require(HasIndustryCampaign && CampaignStartYear == 1980 && GameMonth == 0 && Kernel.Month == 0,
            "expected a committed 1980 career opening");
        // Keep the real opening company population. Use the same historical technology initializer
        // as the non-annual career branch, so a generated handoff cannot mask PDP or synthesize its rights.
        EnsureCompetitorPopulation();
        Industry.AnnualHistory = null;
        TechAvailability.InitializeNewCareer(1980);
        Require(TechAvailability.IsOpeningSystemAvailable("PDP") && TechAvailability.IsOpeningLanguageAvailable("ASM"),
            "1980 historical catalog did not seed PDP and ASM");
        bool normal = mode == "fallback";
        bool established = mode == "signing";
        GlobalSettings.InitializeCareerDifficulty(normal ? GlobalSettings.Difficulty.Normal : GlobalSettings.Difficulty.Hard);
        var studio = _competitor.OperatingStudios.Where(row => row.EmployeeCount == 4 && !EcoGameStartupProtected(row) && F17IndependentCompany(row.Name) &&
            F17VendorCapacity(row) > 0 && PopulationCompany(row.Name) is { Tier: CompetitorTier.Specialist, InRestructuring: false } && row.Money > 0)
            .OrderBy(row => row.MonthlyStaffCost).ThenBy(row => row.Name, StringComparer.Ordinal).First();
        var legal = PopulationCompany(studio.Name);
        legal.Asset = "games";
        legal.SoftwareOnly = false;
        legal.PuzzleAcquired = false;
        legal.OrganizationBound = true;
        legal.Divisions = [new() { Kind = EmpireKind.Games, Staff = studio.EmployeeCount }];
        SetFixtureMonth(2);
        studio.OpenOperatingBooks(StudioPostingMonth);
        decimal openingCapital = normal ? 500000m : 1500000m;
        studio.PostCash((double)openingCapital, StudioCashKind.Sale, "qa-opening-capital", exact: openingCapital);
        int voucherStart = studio.CashCompany.CashBook.Vouchers.Count;
        var orders = new List<StudioOfficeOrder>();
        int engineerCount = normal ? 4 : 8;
        QuoteStudioHiringOffices(studio, engineerCount, orders);
        foreach (var order in orders) studio.SignOffices(order);
        decimal cashBeforeDepartment = studio.Wallet.Available;
        Require(EcoOpenResearchUnit(studio, EmpireKind.Software) && studio.Wallet.Available < cashBeforeDepartment,
            "paid software department did not open");
        Require(!IsSoftwareSpecialist(studio) && legal.Asset == "games" &&
            TechDepartmentActive(studio, EmpireKind.Games) && TechDepartmentActive(studio, EmpireKind.Software),
            "expected an independent games company with paid software research");
        string company = CompetitorAI.IndustryStudioId(studio);
        string region = StudioOfficeRegion(studio) ?? HomeRegion;
        var people = new List<TalentApplicant>();
        for (int index = 1; index <= engineerCount; index++)
        {
            var person = Recruitment.RegisterStaff(studio.Name, new TalentApplicant(0, "QA Software Engineer " + index,
                TalentMarketDomain.Software, 4, 30, 1200, GameMonth, GameMonth, TalentSource.Opening, Specialty: 1) { Region = region });
            studio.SignStaff(person.Contract ?? MarketContract(person.Id), person.Salary, ContractDepartment(person.Domain));
            people.Add(person);
        }
        var roster = RivalResearchRoster(studio, TalentMarketDomain.Software).Where(person => F19Work(person).Course == null).ToArray();
        Require(people.All(person => roster.Any(signed => signed.Id == person.Id)) &&
            RivalResearchCanContribute(RivalProductKind.Software, roster), "signed software roster cannot contribute");
        Require(EcoResearchFunded(studio) && EcoCanResearch(studio, EmpireKind.Software) &&
            RivalResearchAvailableCash(studio) > EcoFirstResearchReserve(studio), "research capital is unavailable after payroll reserves");
        var target = new SoftwareSystemSupport("PDP", 0);
        const string language = "ASM";
        Require(TechAvailability.IsLanguageAvailable(language), "opening assembler is not published");
        Require(F11LanguageEntitled(company, language), "historical assembler entitlement is unavailable");
        Require(B06SoftwareCanUse(company, target.SystemId, language, target.MajorVersion), "PDP software rights are unavailable");
        var tech = new WizardTechnology(this, company, previewDeployment: true);
        Require(ProjectAdaptationRules.Classify(language, null, tech.EcosystemSoftwareTarget(language, null, target)).CanSelect,
            "historical assembler route is incompatible");
        // A closed installation cohort supplies demand through the real device and adoption readers.
        HardwareDevelopment.HardwareSystemSales.Add(new(GameMonth - 1, target.SystemId, target.MajorVersion,
            "qa-firm-software-pdp", IndustryDevice.Desktop, region, 2_000_000, 50));
        VerifySoftwareQuoteAudienceAndLicenseCounterexamples(company, region);
        var installed = new RivalResearchInstalledMarket(this, GameMonth, shareSoftwareSetup: true);
        Require(RivalSoftwareRegions(studio).Contains(region, StringComparer.Ordinal) && installed.Read(region, target).Active > 0 &&
            B04SoftwareAdoption(SoftwareCategory.Office, region, GameMonth, 50) > 0,
            "compatible installed demand is missing");
        Require((installed.Software == null) == SoftwareCandidateReference, "reference toggle did not select the intended setup path");
        var subject = new Dictionary<string, AIStudio> { [company] = studio };
        var toolMaintenance = new List<object>();
        var priorToolProjects = established ? EstablishToolBusiness() : Array.Empty<object>();
        int quoteMonth = GameMonth;
        var rows = new List<string>();
        var before = Positions();
        var previous = SoftwareCandidateSample;
        SoftwareCandidateSample = row => rows.Add(FormattableString.Invariant(row));
        string priorWitness = OS.GetEnvironment("ECO_RESEARCH_WITNESS");
        OS.SetEnvironment("ECO_RESEARCH_WITNESS", company);
        try { PlanResearchForStudios(subject, installed); }
        finally
        {
            SoftwareCandidateSample = previous;
            OS.SetEnvironment("ECO_RESEARCH_WITNESS", priorWitness);
        }
        var decision = EcoTechTrace(GameMonth).Select(value => JsonSerializer.SerializeToElement(value))
            .Where(value => value.TryGetProperty("kind", out var kind) &&
                kind.GetString() is "research_witness_decision" or "research_witness_selected").ToArray();
        var candidates = rows.Where(row => row.StartsWith("candidate|", StringComparison.Ordinal)).ToArray();
        var winner = rows.SingleOrDefault(row => row.StartsWith("winner|", StringComparison.Ordinal));
        var projects = ActiveRivalProductResearch().Where(row => row.CompanyId == company && row.Kind == RivalProductKind.Software &&
            row.DirectionId.StartsWith("software/", StringComparison.Ordinal) && row.Software != null).ToArray();
        var winnerFields = winner?.Split('|');
        string expectedDirection = winnerFields is { Length: > 6 } ? $"software/{(SoftwareCategory)int.Parse(winnerFields[6])}/{GameMonth}" : null;
        var targetProject = projects.SingleOrDefault(project => project.DirectionId == expectedDirection);
        bool targetSigned = targetProject != null;
        var afterQuote = Positions();
        SetFixtureMonth(quoteMonth + 1);
        studio.BillStaff(GameMonth);
        AdvanceRivalProductResearch();
        var vouchers = studio.CashCompany.CashBook.Vouchers.Skip(voucherStart)
            .Select(row => new { Kind = row.Kind.ToString(), row.Source, Amount = row.ExactAmount ?? (decimal)row.Amount }).ToArray();
        decimal wages = -vouchers.Where(row => row.Kind == nameof(StudioCashKind.Payroll) && row.Source == IndustryReplay.StudioKey("salary"))
            .Sum(row => row.Amount);
        GD.Print("FIRM_SOFTWARE_QUOTE " + JsonSerializer.Serialize(new {
            Reference = SoftwareCandidateReference, Assembly = typeof(FirmSoftwareQuoteScenario).Assembly.ManifestModule.ModuleVersionId,
            Mode = mode, company, region, candidates, winner, expectedDirection, targetSigned, decision, priorToolProjects,
            ToolMaintenance = toolMaintenance,
            Channels = rows.Where(row => row.StartsWith("quote|", StringComparison.Ordinal)).ToArray(),
            Projects = projects.Select(project => {
                var line = project.Software.ProductLine;
                var chosen = line.Targets[0];
                return new { project.Id, project.DirectionId, project.StartedMonth, project.RequiredPersonMonths, project.CompletedPersonMonths,
                    Language = line.LanguageId, System = chosen.SystemId, Major = chosen.MajorVersion };
            }).ToArray(),
            SdkReceipts = PlatformSdkReceipts(company), vouchers, wages,
            Contracts = people.Select(person =>
            {
                var contract = studio.Payroll.Contracts.Single(row => row.Source == (person.Contract ?? MarketContract(person.Id)));
                return new { person.Id, contract.Source, contract.Salary, Department = contract.Department.ToString(), contract.Count };
            }).ToArray(),
            Before = before, AfterQuote = afterQuote, AfterWork = Positions() }));
        Require(candidates.Any(row =>
        {
            string[] fields = row.Split('|');
            return fields[2] == language && fields[5] == target.SystemId && fields[6] == "0";
        }), "formal quote did not produce a historical PDP/ASM candidate");
        Require(expectedDirection != null, "formal quote selected no winner");
        Require(projects.Length > 0 && projects.All(project => !string.IsNullOrEmpty(project.Id)), "formal acceptance assigned no project ID");
        Require(targetSigned == established, established ? "consumer winner did not sign after tools shipped" : "expected the historical fallback outcome");
        if (established)
        {
            Require(targetProject.Software.Genre == (int)SoftwareCategory.Office, "expected to sign an Office project");
            Require(vouchers.Any(row => row.Source == "rival-research/" + targetProject.Id && row.Amount < 0),
                "Office research did not post a project labor payment");
        }
        foreach (var project in projects)
        {
            var line = project.Software.ProductLine;
            var chosen = line.Targets[0];
            Require(B06SoftwareCanUse(company, chosen.SystemId, line.LanguageId, chosen.MajorVersion) &&
                HasSoftwarePlatformSdk(company, chosen) && TechAvailability.IsSystemDeployedBy(company, chosen.SystemId),
                "signed project lacks a live deployment or required entitlement");
        }
        Require(wages >= people.Sum(person => (decimal)person.Salary) && studio.Payroll.WageBalance == 0, "signed engineers were not paid");
        var advanced = targetProject ?? projects[0];
        Require(advanced.CompletedPersonMonths > 0 && people.Any(person => advanced.F19Contributors.GetValueOrDefault(person.Id) > 0),
            "signed software project did not advance");

        object[] EstablishToolBusiness()
        {
            string[] tools = ["software/system-tools", "software/developer-tools", "software/development-suite"];
            PlanResearchForStudios(subject, installed);
            var starts = ActiveRivalProductResearch().Where(project => project.CompanyId == company &&
                tools.Contains(project.DirectionId, StringComparer.Ordinal)).ToArray();
            Require(starts.Length == tools.Length && starts.All(project => project.Software != null),
                "the established-business case could not fund its three initial tool projects");
            var desktopIds = starts.Select(project => project.Software.DesktopId).ToArray();
            Require(desktopIds.All(id => !string.IsNullOrEmpty(id)) &&
                desktopIds.Distinct(StringComparer.Ordinal).Count() == tools.Length, "initial tool projects did not have unique desktop IDs");
            const int lastOperatingMonth = 24;
            bool readyToQuote = false;
            while (GameMonth < lastOperatingMonth && !readyToQuote)
            {
                SetFixtureMonth(GameMonth + 1);
                studio.BillStaff(GameMonth);
                AdvanceRivalProductResearch();
                // Sample after the production entry point has processed and scheduled maintenance.
                bool toolsFinished = starts.All(project =>
                    _rivalProductResearch.FinishedDirections.Contains(DirectionKey(company, project.DirectionId)));
                bool maintaining = RivalSoftwareMaintaining(company);
                readyToQuote = toolsFinished && !maintaining;
                var scheduled = _rivalProductResearch.SoftwareLibrary.Where(product => product.CompanyId == company &&
                    product.Release.MaintenanceDue > 0).Select(product => product.Release)
                    .OrderBy(release => release.Plan.DesktopId, StringComparer.Ordinal)
                    .Select(release => new { release.Plan.DesktopId, Type = release.Maintenance.ToString(),
                        DueDay = release.MaintenanceDue, RemainingPersonDays = release.F06MaintenancePersonDays,
                        Target = release.ProductLine?.Work?.System }).ToArray();
                toolMaintenance.Add(new { Month = GameMonth, BusinessDay, ToolsFinished = toolsFinished,
                    Maintaining = maintaining, ReadyToQuote = readyToQuote, Scheduled = scheduled });
            }
            // Publication retains the work ID but stores a launch copy of the plan.
            var publications = starts.Select((project, index) =>
            {
                string desktopId = desktopIds[index];
                var plan = project.Software;
                var matches = _rivalProductResearch.SoftwareLibrary.Where(product => product.CompanyId == company &&
                    string.Equals(product.Release.Plan.DesktopId, desktopId, StringComparison.Ordinal)).ToArray();
                var releases = matches.Select(product => new { product.Release.Plan.LaunchDay,
                    LaunchMonth = product.Release.ProductLine?.LaunchMonth }).ToArray();
                bool finished = _rivalProductResearch.FinishedDirections.Contains(DirectionKey(company, project.DirectionId));
                bool active = _rivalProductResearch.Active.Contains(project);
                var blockers = new List<string>();
                if (releases.Length == 0) blockers.Add("no release for company and desktop ID");
                if (releases.Length > 1) blockers.Add("multiple releases for company and desktop ID");
                if (releases.Any(release => release.LaunchDay <= 0 || release.LaunchMonth == null ||
                    release.LaunchMonth < project.StartedMonth || release.LaunchMonth > GameMonth))
                    blockers.Add("invalid recorded launch day or month");
                if (!finished) blockers.Add("direction was not registered as finished");
                if (active) blockers.Add("research project is still active");
                if (plan.Progress != 100 || project.CompletedPersonMonths != project.RequiredPersonMonths)
                    blockers.Add("recorded development work is incomplete");
                if (releases.Length == 0)
                {
                    if (!plan.HasValidPrices || !EraSoftwareMode(plan.Mode)) blockers.Add("invalid price or unavailable business model");
                    if (!F11ExistingProjectEntitled(company, plan.ProductLine.LanguageId)) blockers.Add("missing project language entitlement");
                    foreach (var route in plan.ProductLine.Targets)
                    {
                        if (!B06SoftwareCanUse(company, route.SystemId, plan.ProductLine.LanguageId, route.MajorVersion))
                            blockers.Add($"system license unavailable for {route.SystemId}/{route.MajorVersion}");
                        if (FixF10OsPermission(route) < plan.ProductLine.RequiredSystemPermission)
                            blockers.Add($"system permission too low for {route.SystemId}/{route.MajorVersion}");
                        if (!HasSoftwarePlatformSdk(company, route) && !HasSoftwarePlatformSdk(RivalTechCompany(studio.Name), route))
                            blockers.Add($"SDK unavailable for {route.SystemId}/{route.MajorVersion}");
                    }
                    if (SoftwareProductLine.ValidatePlan(plan, plan.Year) is { } invalidPlan) blockers.Add(invalidPlan);
                    if (BusinessDay <= 0 || plan.LaunchDay > BusinessDay) blockers.Add("launch day is outside the current business day");
                    // Preview the self-published route for diagnostics without renewing, submitting or paying.
                    var preview = plan.LaunchPreview(BusinessDay);
                    preview.Deal = SoftwareDeal.Self;
                    var quote = PreviewSoftwareLaunchFor(preview, MarketOwner(studio.Name), region, SoftwareMarket.Rating(preview), studio: studio);
                    if (!quote.Allowed) blockers.Add("launch quote blocked: " + quote.Block);
                    if (quote.NeedsSubmission) blockers.Add("launch quote requires review submission");
                }
                return new { project.Id, project.DirectionId, DesktopId = desktopId, plan.Progress,
                    project.RequiredPersonMonths, project.CompletedPersonMonths, Finished = finished, Active = active,
                    Releases = releases, Blockers = blockers };
            }).ToArray();
            var pending = publications.Where(publication => publication.Blockers.Count > 0).ToArray();
            Require(pending.Length == 0, "tool projects failed publication verification: " +
                JsonSerializer.Serialize(new { Pending = pending, ToolMaintenance = toolMaintenance }));
            Require(readyToQuote, $"no maintenance-free planning boundary through month {lastOperatingMonth}: " +
                JsonSerializer.Serialize(new { Publications = publications, ToolMaintenance = toolMaintenance }));
            Require(RivalResearchAvailableCash(studio) > EcoFirstResearchReserve(studio),
                "published tools exhausted Office research funding: " + JsonSerializer.Serialize(publications));
            installed = new RivalResearchInstalledMarket(this, GameMonth, shareSoftwareSetup: true);
            return publications;
        }

        void SetFixtureMonth(int month)
        {
            // The probe invokes research directly and does not close unrelated industries.
            if (established)
            {
                // The month rollover settles through Start(nextMonth) before incrementing GameMonth.
                _settledBusinessDays = _calendar.Start(month);
                MonthProgress = 0;
            }
            GameMonth = Kernel.Month = Industry.LastMonth = month;
            TechAvailability.AdvanceMonth(CalendarYearAt(month), month);
            Require(Kernel.InFlight == null && !Kernel.Interrupted && TechAvailability.Month == month, "fixture clocks diverged");
            Require(!established || BusinessDay == _calendar.Start(GameMonth) + 1, "fixture business day is off the month boundary");
        }

        KeyValuePair<string, ulong>[] Positions() => ReplayStreams.Positions.OrderBy(row => row.Key, StringComparer.Ordinal).ToArray();
    }

    private void VerifySoftwareQuoteAudienceAndLicenseCounterexamples(string company, string region)
    {
        var installed = new RivalResearchInstalledMarket(this, GameMonth, shareSoftwareSetup: true);
        var noOs = new SoftwareSystemSupport("qa-no-forecast-os", 1);

        var withForecastEntry = new SoftwareSystemSupport("qa-live-os-forecast", 1);
        var os = new OsProduct { Id = withForecastEntry.SystemId, Name = "QA Live Forecast OS", CompanyId = PlayerTechCompany,
            License = new(OsLicensePolicy.Retail, 1), Versions = [new() { Major = 1, ReleasedMonth = GameMonth }] };
        OsProjects.Products.Add(os);
        try
        {
            var lookups = new SoftwareQuoteLookups(this, new SoftwareQuoteCatalog(this, GameMonth));
            if (!NoRivalSoftwareAudience(noOs, installed, lookups, false, region, [region]))
                throw new InvalidOperationException("unpublished OS with no installed audience should be pruned");
            if (NoRivalSoftwareAudience(withForecastEntry, installed, lookups, false, region, [region]))
                throw new InvalidOperationException("zero-install supported OS must retain the future-hardware forecast entry");
            if (!NoRivalSoftwareAudience(withForecastEntry, installed, lookups, true, region, [region]))
                throw new InvalidOperationException("specialist with no home installs should be pruned");
        }
        finally { OsProjects.Products.Remove(os); }

        var pressureProduct = new PressureProduct(PlayerTechCompany, PressureProductKind.System, "qa-license-order");
        string buyer = PressureRecipient(company, PressureProductKind.System);
        var market = new PressureMarketKey(region, MarketDeviceForm.Computer.ToString(), "system");
        var otherMarket = market with { RegionId = region + "-qa-other" };
        var first = new PressureRestriction(pressureProduct, buyer,
            new(PressureAction.Terms, Terms: PressureLicenseTerms.LimitedTerm, TermMonths: 1), GameMonth, otherMarket, EntryId: 31);
        var global = first with { Market = null, EntryId = 32 };
        var chosen = first with { Measure = first.Measure with { TermMonths = 4 } };
        var lowerRule = new F24LicenseAccount(30, pressureProduct, buyer, otherMarket, GameMonth - 1, 0, 0, 0, 0, -1)
            { B09SignedRule = first };
        var firstTie = lowerRule with { RuleId = 31, B09SignedRule = chosen };
        var secondTie = firstTie with { B09SignedRule = first };
        var future = firstTie with { SignedMonth = GameMonth + 1 };
        int rulesStart = Pressure.Restrictions.Count;
        int accountsStart = Industry.F24LicenseAccounts.Count;
        Pressure.Restrictions.AddRange([first, global]);
        Industry.F24LicenseAccounts.AddRange([lowerRule, firstTie, secondTie, future]);
        try
        {
            var indexed = new SoftwareQuoteLookups(this, new SoftwareQuoteCatalog(this, GameMonth));
            var wildcard = B09LicenseEffects(pressureProduct, buyer, GameMonth, null, lookups: indexed);
            var explicitMarket = B09LicenseEffects(pressureProduct, buyer, GameMonth, market, lookups: indexed);
            if (wildcard != B09LicenseEffects(pressureProduct, buyer, GameMonth, null) ||
                explicitMarket != B09LicenseEffects(pressureProduct, buyer, GameMonth, market) ||
                wildcard.ContractRule?.Measure.TermMonths != 4 || explicitMarket.ContractRule?.EntryId != global.EntryId)
                throw new InvalidOperationException("indexed licensing changed market scope, RuleId order, or same-value first match");

            var denied = new PressureRestriction(pressureProduct, buyer, new(PressureAction.Refuse), GameMonth, market);
            Pressure.Restrictions.Add(denied);
            var withRefusal = new SoftwareQuoteLookups(this, new SoftwareQuoteCatalog(this, GameMonth));
            if (B09LicenseEffects(pressureProduct, buyer, GameMonth, market, lookups: withRefusal).CanLicense)
                throw new InvalidOperationException("live refusal was ignored");
            var remedy = new PressureCase(pressureProduct.OwnerId, market, GameMonth, true, [buyer],
                ReviewUntil: GameMonth + 1, Forced: true);
            Pressure.Cases.Add(remedy);
            try
            {
                var remedied = B09LicenseEffects(pressureProduct, buyer, GameMonth, market, lookups: withRefusal);
                if (!remedied.CanLicense || !remedied.MandatoryAccess ||
                    remedied != B09LicenseEffects(pressureProduct, buyer, GameMonth, market))
                    throw new InvalidOperationException("indexed licensing missed the live exact-market remedy");
            }
            finally { Pressure.Cases.Remove(remedy); }
        }
        finally
        {
            Pressure.Restrictions.RemoveRange(rulesStart, Pressure.Restrictions.Count - rulesStart);
            Industry.F24LicenseAccounts.RemoveRange(accountsStart, Industry.F24LicenseAccounts.Count - accountsStart);
        }
    }
}
#endif
