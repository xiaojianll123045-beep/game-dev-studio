#if DEBUG
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private const int RivalAutonomyLastMonth = 72;
    private const int RivalAutonomyReplayMonths = 6;

    internal void RunRivalAutonomyRegression()
    {
        const string slot = StudioSaveLibrary.Folder + "tech-realism-rival-autonomy.json";
        string annualHash = AnnualHistory.SnapshotHash;
        var watch = Stopwatch.StartNew();
        void CheckMemory(string stage)
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            long cells = 0, runs = 0;
            foreach (var group in Kernel.DynamicMarket.Cohorts.Groups)
                if (group.SavingsBuckets != null) foreach (var bucket in group.SavingsBuckets) {
                    cells += bucket.Cells.Count;
                    foreach (var cell in bucket.Cells) runs += cell.Runs.Count;
                }
            long peak = process.PeakWorkingSet64;
            GD.Print($"RIVAL_MEMORY month={GameMonth} stage={stage} peak={peak} rss={process.WorkingSet64} heap={GC.GetTotalMemory(false)} cells={cells} runs={runs}");
            Need(peak <= 4294967296L, $"4 GiB limit exceeded month={GameMonth} stage={stage} peak={peak}");
        }
        CheckMemory("opening");
        var starts = new Dictionary<(string Company, RivalProductKind Kind, string Id), RivalProductResearchProject>();
        var finishedLanguages = new HashSet<string>(StringComparer.Ordinal);
        var finishedSystems = new HashSet<string>(StringComparer.Ordinal);
        var adoptedLanguages = new HashSet<string>(StringComparer.Ordinal);
        var adoptedSystems = new HashSet<string>(StringComparer.Ordinal);
        var updatedLanguages = new HashSet<string>(StringComparer.Ordinal);
        var versioned = new HashSet<string>(StringComparer.Ordinal);
        bool LanguageCycleComplete() => adoptedLanguages.Any(id => updatedLanguages.Contains(id) && versioned.Contains(id));
        var updatedSystems = new HashSet<string>(StringComparer.Ordinal);
        bool checkedFunds = false, checkedCompiler = false, checkedIsa = false, replayed = false;
        int checkpoint = -1;
        string[] checkpointRows = null;
        var forward = new List<string[]>();

        Directory.CreateDirectory(StudioSaveLibrary.FullPath(StudioSaveLibrary.Folder));
        while (GameMonth < RivalAutonomyLastMonth)
        {
            GD.Print($"RIVAL_AUTONOMY CLOSE next={GameMonth+1} elapsed={watch.ElapsedMilliseconds}");
            CloseIndustryHeadlessMonth();
            CheckMemory("closed");
            GD.Print($"RIVAL_AUTONOMY OBSERVE month={GameMonth} elapsed={watch.ElapsedMilliseconds}");
            Observe();
            if (checkpoint < 0 && (ActiveRivalProductResearch().Any(p => p.CompletedPersonMonths > 0 &&
                   (p.Kind == RivalProductKind.OperatingSystem || p.Kind == RivalProductKind.Language &&
                    p.DirectionId.StartsWith("language/", StringComparison.Ordinal))) || GameMonth == 18))
            {
                checkpoint = GameMonth;
                checkpointRows = RivalAutonomySnapshot();
                Need(SaveRoundtripManual(slot), "save committed checkpoint");
                CheckMemory("saved");
                GD.Print($"RIVAL_AUTONOMY SAVE month={checkpoint} rows={checkpointRows.Length} digest={Digest(checkpointRows)}");
            }
            else if (checkpoint >= 0 && !replayed)
            {
                forward.Add(RivalAutonomySnapshot());
                if (forward.Count == RivalAutonomyReplayMonths)
                {
                    var replaced = CapturePreviousCampaign();
                    int collections = GC.CollectionCount(2);
                    Need(SaveRoundtripLoad(slot) && GameMonth == checkpoint && Kernel.Month == checkpoint &&
                        AnnualHistory?.SnapshotHash == annualHash, "load committed checkpoint with annual opening identity");
                    Compare(checkpointRows, RivalAutonomySnapshot(), "load");
                    CheckMemory("loaded");
                    TracePreviousCampaign(replaced);
                    foreach (var expected in forward)
                    {
                        CloseIndustryHeadlessMonth();
                        Compare(expected, RivalAutonomySnapshot(), "replay");
                        GD.Print($"RIVAL_REPLACED month={GameMonth} alive={replaced.IsAlive} collections={GC.CollectionCount(2)-collections}");
                        CheckMemory("replay");
                    }
                    replayed = true;
                    GD.Print($"RIVAL_AUTONOMY REPLAY through={GameMonth} digest={Digest(forward[^1])}");
                }
            }

            if ((!checkedFunds || !checkedCompiler || !checkedIsa) && (GameMonth == 1 || GameMonth % 6 == 0))
                CheckRivalAutonomyRestrictions(ref checkedFunds, ref checkedCompiler, ref checkedIsa);
            if (GameMonth % 6 == 0)
                GD.Print($"RIVAL_AUTONOMY MONTH month={GameMonth} elapsed={watch.Elapsed.TotalSeconds:F1}s starts={starts.Count} " +
                    $"release={finishedLanguages.Count}/{finishedSystems.Count} adoption={adoptedLanguages.Count}/{adoptedSystems.Count} updates={updatedLanguages.Count}/{updatedSystems.Count}");
            if (replayed && checkedFunds && checkedCompiler && checkedIsa && LanguageCycleComplete() &&
                updatedSystems.Overlaps(adoptedSystems)) break;
        }

        var missing = new List<string>();
        if (!checkedFunds) missing.Add("funded/unfunded planning pair");
        if (!checkedCompiler) missing.Add("missing compiler gate");
        if (!checkedIsa) missing.Add("verified board with missing ISA backend");
        if (!replayed) missing.Add("save/replay");
        if (finishedLanguages.Count == 0) missing.Add("paid language publication");
        if (finishedSystems.Count == 0) missing.Add("paid OS publication");
        if (adoptedLanguages.Count == 0) missing.Add("third-party language deployment");
        if (!updatedLanguages.Overlaps(adoptedLanguages)) missing.Add("paid toolchain update to a third-party adopted language");
        if (!LanguageCycleComplete()) missing.Add("language release revision on the same adopted and upgraded product");
        if (!updatedSystems.Overlaps(adoptedSystems)) missing.Add("third-party OS adoption and update of the same OS");
        Need(missing.Count == 0, "missing natural witnesses: " + string.Join(", ", missing));
        string[] finalRows = RivalAutonomySnapshot();
        Need(SaveRoundtripManual(slot) && SaveRoundtripLoad(slot) && AnnualHistory?.SnapshotHash == annualHash,
            "save and reload published products, adoption and update");
        Compare(finalRows, RivalAutonomySnapshot(), "released portfolio load");
        CheckMemory("final");
        GD.Print($"RIVAL_AUTONOMY FINAL month={GameMonth} digest={Digest(finalRows)}");

        void Observe()
        {
            Need(Kernel.Month == GameMonth && _rivalProductResearch.LastPlanningMonth == GameMonth &&
                _rivalProductResearch.LastProgressMonth == GameMonth, "full production planning/progress close");
            var studios = RivalResearchStudios();
            foreach (var project in ActiveRivalProductResearch().Where(p => p.StartedMonth == GameMonth && IsAutonomyWork(p)))
            {
                Need(project.CompletedPersonMonths == 0 && project.RequiredPersonMonths > 0, "start before paid progress: " + project.Id);
                Need(starts.TryAdd((project.CompanyId, project.Kind, project.Id), project),
                    "duplicate project start: " + project.CompanyId + "/" + project.Id);
            }

            // Published portfolio rows persist. Join to the observed AI start and the legal employer’s book.
            var languages = LanguageResearch.Supplement.PublishedLanguages.Where(p => starts.ContainsKey((p.CompanyId, RivalProductKind.Language, p.Id))).ToArray();
            var systems = OsProjects.Products.Where(p => starts.ContainsKey((p.CompanyId, RivalProductKind.OperatingSystem, p.Id))).ToArray();
            foreach (var language in languages.Where(p => !finishedLanguages.Contains(p.Id)))
            {
                var start = starts[(language.CompanyId, RivalProductKind.Language, language.Id)];
                int release = TechAvailability.GetLanguageReleaseMonth(language.LanguageId) ?? -1;
                decimal loaded = ResearchCost(studios, language.CompanyId, language.Id);
                Need(language.CompanyId == start.CompanyId && release > start.StartedMonth && release == GameMonth &&
                    TechAvailability.GetLanguagePublisher(language.LanguageId) == language.CompanyId &&
                    TechAvailability.IsLanguageDeployedBy(language.CompanyId, language.LanguageId) &&
                    language.CompletedPersonMonths == language.RequiredPersonMonths && language.Spent > 0 && loaded == language.Spent,
                    "paid language publication: " + language.Id);
                AssertResearchDebit(studios[language.CompanyId], language.Id, loaded, start.StartedMonth, release);
                finishedLanguages.Add(language.Id);
                GD.Print($"RIVAL_AUTONOMY LANGUAGE company={language.CompanyId} project={language.Id} id={language.LanguageId} start={start.StartedMonth} release={release} loaded={loaded}");
            }
            foreach (var language in languages) {
                var latest = F11Latest(language.LanguageId);
                if ((latest.Major > 1 || latest.Minor > 0) && versioned.Add(language.Id))
                    GD.Print($"RIVAL_AUTONOMY VERSION month={GameMonth} language={language.LanguageId} version={latest.Major}.{latest.Minor}");
            }
            if (languages.Any(p => !updatedLanguages.Contains(p.Id)))
            {
                var waiting = languages.Where(p => !updatedLanguages.Contains(p.Id)).ToDictionary(p => (p.CompanyId, p.LanguageId));
                foreach (var tool in LanguageResearch.Projects)
                {
                    if (tool.ToolPlan == null || tool.State != LanguageResearchState.Completed ||
                        !waiting.TryGetValue((tool.CompanyId, tool.LanguageId), out var language) ||
                        !starts.TryGetValue((tool.CompanyId, RivalProductKind.Language, tool.Id), out var start)) continue;
                    int released = TechAvailability.GetLanguageReleaseMonth(language.LanguageId).Value;
                    int completed = (tool.CompletedYear - CampaignStartYear) * 12 + tool.CompletedMonth - 1;
                    decimal loaded = ResearchCost(studios, tool.CompanyId, tool.Id);
                    Need(start.StartedMonth >= released && completed > start.StartedMonth && completed <= GameMonth &&
                        tool.CompletedPersonMonths == tool.RequiredPersonMonths && loaded == tool.Spent && loaded > 0m,
                        "paid toolchain update: " + tool.Id);
                    AssertResearchDebit(studios[tool.CompanyId], tool.Id, loaded, start.StartedMonth, completed);
                    updatedLanguages.Add(language.Id);
                    waiting.Remove((tool.CompanyId, tool.LanguageId));
                    GD.Print($"RIVAL_AUTONOMY LANGUAGE_UPDATE company={tool.CompanyId} id={tool.LanguageId} work={tool.Id} component={tool.ToolPlan.Component} month={completed} loaded={loaded}");
                }
            }
            foreach (var system in systems)
            {
                var start = starts[(system.CompanyId, RivalProductKind.OperatingSystem, system.Id)];
                var first = system.Versions[0];
                if (finishedSystems.Add(system.Id))
                {
                    decimal loaded = ResearchCost(studios, system.CompanyId, system.Id);
                    Need(system.CompanyId == start.CompanyId && first.Major == 1 && first.ReleasedMonth == GameMonth &&
                        first.ReleasedMonth > start.StartedMonth && TechAvailability.GetSystemReleaseMonth(system.Id) == first.ReleasedMonth &&
                        TechAvailability.GetSystemPublisher(system.Id) == system.CompanyId &&
                        TechAvailability.IsSystemDeployedBy(system.CompanyId, system.Id) && first.Hardware.Count > 0 &&
                        OsProjects.Projects.Any(p => p.Id == system.Id && p.Status == OsProjectStatus.Published && p.Progress == 1) && loaded > 0,
                        "paid OS publication: " + system.Id);
                    AssertResearchDebit(studios[system.CompanyId], system.Id, loaded, start.StartedMonth, first.ReleasedMonth);
                    GD.Print($"RIVAL_AUTONOMY OS company={system.CompanyId} id={system.Id} start={start.StartedMonth} release={first.ReleasedMonth} loaded={loaded}");
                }
                if (updatedSystems.Contains(system.Id)) continue;
                var major = system.Versions.Skip(1).FirstOrDefault(v => v.DevelopmentWorkId != null &&
                    starts.ContainsKey((system.CompanyId, RivalProductKind.OsMajor, v.DevelopmentWorkId)));
                if (major != null)
                {
                    var work = starts[(system.CompanyId, RivalProductKind.OsMajor, major.DevelopmentWorkId)];
                    decimal cost = ResearchCost(studios, system.CompanyId, work.Id);
                    Need(work.Kind == RivalProductKind.OsMajor && work.CompanyId == system.CompanyId &&
                        work.StartedMonth >= first.ReleasedMonth && major.ReleasedMonth > work.StartedMonth && cost > 0,
                        "paid OS major update: " + system.Id);
                    AssertResearchDebit(studios[system.CompanyId], work.Id, cost, work.StartedMonth, major.ReleasedMonth);
                    updatedSystems.Add(system.Id);
                    GD.Print($"RIVAL_AUTONOMY OS_UPDATE company={system.CompanyId} id={system.Id} major={major.Major} month={major.ReleasedMonth} loaded={cost}");
                }
            }

            if (languages.Any(p => !adoptedLanguages.Contains(p.Id)) || systems.Any(p => !adoptedSystems.Contains(p.Id)))
            {
                var tech = TechAvailability.CaptureSave();
                foreach (var language in languages.Where(p => !adoptedLanguages.Contains(p.Id)))
                {
                    int released = TechAvailability.GetLanguageReleaseMonth(language.LanguageId).Value;
                    var buyer = tech.LanguageDeployments.FirstOrDefault(row => row.Id == language.LanguageId &&
                        row.ReadyMonth >= released && row.ReadyMonth <= GameMonth && IndependentBuyer(row.CompanyId, language.CompanyId));
                    if (buyer == null) continue;
                    Need(TechAvailability.IsLanguageDeployedBy(buyer.CompanyId, language.LanguageId), "ready third-party toolchain");
                    adoptedLanguages.Add(language.Id);
                    GD.Print($"RIVAL_AUTONOMY LANGUAGE_ADOPTION id={language.LanguageId} publisher={language.CompanyId} buyer={buyer.CompanyId} ready={buyer.ReadyMonth}");
                }
                var waiting = systems.Where(p => !adoptedSystems.Contains(p.Id)).ToDictionary(p => p.Id, StringComparer.Ordinal);
                foreach (var deployment in tech.SystemDeployments)
                    if (waiting.TryGetValue(deployment.Id, out var system) && IndependentBuyer(deployment.CompanyId, system.CompanyId))
                        RecordOsAdoption(system, deployment.CompanyId, "deployment");
                if (waiting.Count > 0)
                    foreach (var sale in HardwareDevelopment.HardwareSystemSales)
                        if (sale.SystemId != null && waiting.TryGetValue(sale.SystemId, out var system) && sale.Units > 0 &&
                            system.FindVersion(sale.MajorVersion) is { } version && (sale.OsInstallMonth ?? sale.Month) >= version.ReleasedMonth &&
                            IndependentBuyer(sale.HardwareOwner, system.CompanyId))
                            RecordOsAdoption(system, sale.HardwareOwner, $"installed:{sale.Units}");

                bool IndependentBuyer(string buyer, string seller) => buyer != null && buyer != seller &&
                    studios.TryGetValue(buyer, out var studio) && studio.IsOperating && !ControlsCorporateStudio(studio) &&
                    !ControlledResearchPublisher(buyer, seller) && !ControlledResearchPublisher(seller, buyer);
                void RecordOsAdoption(OsProduct system, string buyer, string evidence)
                {
                    waiting.Remove(system.Id);
                    adoptedSystems.Add(system.Id);
                    GD.Print($"RIVAL_AUTONOMY OS_ADOPTION id={system.Id} publisher={system.CompanyId} buyer={buyer} month={GameMonth} evidence={evidence}");
                }
            }
        }

        void Compare(string[] expected, string[] actual, string phase)
        {
            if (expected.SequenceEqual(actual, StringComparer.Ordinal)) return;
            int first = 0;
            while (first < Math.Min(expected.Length, actual.Length) && expected[first] == actual[first]) first++;
            throw new InvalidOperationException($"Rival autonomy {phase} M{GameMonth} row {first} " +
                $"expected={expected.ElementAtOrDefault(first)} actual={actual.ElementAtOrDefault(first)}");
        }
    }

    private static bool IsAutonomyWork(RivalProductResearchProject project) => project.Kind is
        RivalProductKind.Compiler or RivalProductKind.Language or RivalProductKind.OperatingSystem or RivalProductKind.OsMajor;

    private static decimal ResearchCost(Dictionary<string, AIStudio> studios, string company, string id) =>
        studios.GetValueOrDefault(company)?.FinanceBook?.ResearchTax.Projects.GetValueOrDefault(id)?.Cost ?? 0m;

    private static void AssertResearchDebit(AIStudio studio, string id, decimal loaded, int started, int released)
    {
        var vouchers = studio.CashCompany?.CashBook?.Vouchers.Where(v => v.Source == "rival-research/" + id).ToArray() ?? [];
        decimal debit = -vouchers.Sum(v => v.ExactAmount ?? 0m);
        Need(vouchers.Length > 0 && debit > 0m && debit <= loaded && vouchers.All(v =>
            v.Kind == StudioCashKind.Expense && v.ExactAmount < 0m && v.Month > started && v.Month <= released),
            $"actual research charge company={CompetitorAI.IndustryStudioId(studio)} id={id} debit={debit} loaded={loaded}");
    }

    private static void Need(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Rival autonomy: " + message);
    }

    private static string Digest(string[] rows) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", rows))));

    private void CheckRivalAutonomyRestrictions(ref bool funds, ref bool compiler, ref bool isa)
    {
        var studios = RivalResearchStudios().Where(pair => pair.Value.IsOperating && !CourtFrozen(pair.Value.Name) &&
            !ControlsCorporateStudio(pair.Value) && EcoCanResearch(pair.Value, EmpireKind.Compiler)).ToArray();
        var active = ActiveRivalProductResearch().ToLookup(p => p.CompanyId, StringComparer.Ordinal);
        var catalog = TechHistoryCatalog.Current.Languages.Where(l => l.PersonYears > 0 &&
            !TechAvailability.IsLanguageAvailable(l.Id)).ToArray();
        var signals = new Dictionary<AiResearchLine, double>();
        int year = CalendarYearAt(GameMonth);
        if (!funds)
        {
            foreach (var (id, studio) in studios.OrderByDescending(row => row.Value.Wallet.Available).Take(20))
            {
                var projects = active[id].ToArray();
                decimal available = Math.Max(0, RivalResearchAvailableCash(studio) - projects.Sum(p => RemainingRivalResearchBudget(studio, p)));
                if (available <= 0) continue;
                var viable = LanguageOptions(studio, id, projects, available).FirstOrDefault(o =>
                    o.Candidate.AffordableAndStaffed && o.Candidate.CanStartUnderSharedRules && o.Budget > 0);
                if (viable == null) continue;
                var poor = LanguageOptions(studio, id, projects, 0m).FirstOrDefault(o => o.Candidate.Id == viable.Candidate.Id);
                // The planner can shrink the scope of a custom project before testing funding.
                Need(poor != null && poor.Budget > 0 && !poor.Candidate.AffordableAndStaffed &&
                    poor.Candidate.CanStartUnderSharedRules && poor.Candidate.Line == AiResearchLine.Language,
                    "same real employer and proposal must fail planning at zero discretionary budget");
                decimal wallet = studio.Wallet.Available;
                decimal Cost() => studio.FinanceBook?.ResearchTax.Projects.GetValueOrDefault("qa-unfunded")?.Cost ?? 0m;
                decimal cost = Cost();
                int vouchers = studio.CashCompany?.CashBook?.Vouchers.Count ?? 0;
                Need(!TryAttributeRivalResearchLabor(studio, wallet + 1m, 0m, "qa-unfunded") &&
                    studio.Wallet.Available == wallet && vouchers == (studio.CashCompany?.CashBook?.Vouchers.Count ?? 0) &&
                    Cost() == cost,
                    "unaffordable production settlement must leave the actual wallet and books untouched");
                funds = true;
                GD.Print($"RIVAL_AUTONOMY FUNDS company={id} month={GameMonth} wallet={wallet} free={available} quote={viable.Budget}");
                break;
            }
        }
        if (!compiler)
        {
            var blocked = studios.FirstOrDefault(row => !WorldTechnology.CanUseAt(TechParty(row.Value), "compiler", GameMonth));
            var language = catalog.FirstOrDefault(l => WorldTechCatalog.PrerequisitesFor(WorldTechCatalog.LanguageTechnologyId(l.Id))?.Contains("compiler") == true);
            if (blocked.Value != null && language != null)
            {
                var plan = CatalogLanguagePlan(language);
                Need(!CanDevelopCatalogLanguage(blocked.Key, language.Id) &&
                    !LanguageResearch.TryQuoteLanguage(plan, blocked.Key, year, GameMonth % 12 + 1, out _, out _),
                    "named language must reject a company without the compiler prerequisite");
                decimal wallet = RivalResearchAvailableCash(blocked.Value);
                Need(!LanguageOptions(blocked.Value, blocked.Key, active[blocked.Key].ToArray(), wallet).Any(),
                    "planning must not offer first releases to a company without a compiler");
                compiler = true;
                GD.Print($"RIVAL_AUTONOMY COMPILER company={blocked.Key} month={GameMonth} language={language.Id}");
            }
        }
        if (!isa)
        {
            var targets = PlayerOsHardwareTargets().Where(t => IsaLanguageReady("ASM", t.CpuFamily)).ToArray();
            var languages = TechAvailability.AvailableLanguageIds.Where(id => id != "ASM").ToArray();
            var design = new OsSystemDesign(OsKernel.Monitor, OsScheduler.SingleTask, OsUserModel.SingleUser,
                OsMemoryModel.Flat, OsInterface.None, OsSystemApi.Native, OsSecurityModel.None);
            foreach (var (company, studio) in studios.Take(12))
            {
                var pair = (from target in targets where design.SupportsHardware(target)
                            from language in languages
                            where F11LanguageAllowed(company, language) && !IsaLanguageReady(language, target.CpuFamily)
                            select (Target: target, Language: language)).FirstOrDefault();
                if (pair.Target == null) continue;
                OsProjectProposal Proposal(string language) => new()
                {
                    Id = "qa-rival-isa", Name = "QA rival ISA quote", Design = design, TargetHardware = pair.Target,
                    PrimaryLanguageId = language, Scale = OsProjectScale.Small,
                    CostPerPersonYear = OsProjectRules.CostPerPersonYear(RivalRegionalStartingPay(studio))
                };
                Need(TryQuoteOsProject(company, Proposal("ASM"), out var valid) && valid.RequiredPersonYears > 0 &&
                    valid.IsaLanguages.GetValueOrDefault(pair.Target.CpuFamily) == "ASM" &&
                    !TryQuoteOsProject(company, Proposal(pair.Language), out _),
                    "licensed published language without the verified board’s ISA backend must fail while ASM succeeds");
                isa = true;
                GD.Print($"RIVAL_AUTONOMY ISA company={company} month={GameMonth} board={pair.Target.Id} isa={pair.Target.CpuFamily} blocked={pair.Language}");
                break;
            }
        }

        IEnumerable<RivalResearchOption> LanguageOptions(AIStudio studio, string company, RivalProductResearchProject[] projects, decimal cash) =>
            BuildRivalResearchOptions(studio, company, year, projects, cash, signals, firstLanguagesOnly: true)
                .TakeWhile(o => o.Candidate.Line == AiResearchLine.Language)
                .Where(o => o.Candidate.Id.StartsWith("language/", StringComparison.Ordinal));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private System.WeakReference CapturePreviousCampaign()
    {
        GD.Print($"RIVAL_CACHE campus={ReferenceEquals(_campusComfort.Campaign, Industry)}");
        return new System.WeakReference(Industry);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private void TracePreviousCampaign(System.WeakReference previous)
    {
        if (previous.Target is not IndustryCampaignData old) return;
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        foreach (var field in typeof(GameManager).GetFields(flags)) {
            var value = field.GetValue(this);
            if (value == null) continue;
            if (ReferenceEquals(value, old)) GD.Print("RIVAL_ROOT " + field.Name);
            if (value.GetType().Assembly != typeof(GameManager).Assembly) continue;
            foreach (var nested in value.GetType().GetFields(flags))
                if (nested.FieldType.IsAssignableFrom(typeof(IndustryCampaignData)) && ReferenceEquals(nested.GetValue(value), old))
                    GD.Print($"RIVAL_ROOT {field.Name}.{nested.Name}");
        }
    }

    private string[] RivalAutonomySnapshot()
    {
        var rows = new List<string>();
        void Add(string kind, object data) => rows.Add(kind + " " + JsonSerializer.Serialize(data));
        Add("clock", new { GameMonth, Kernel.Month, _rivalProductResearch.LastPlanningMonth, _rivalProductResearch.LastProgressMonth });
        var companies = RivalResearchStudios();
        var active = ActiveRivalProductResearch().Where(IsAutonomyWork).ToArray();
        var languages = LanguageResearch.Projects.Where(p => p.CompanyId != ProductResearchCompany).ToArray();
        var products = OsProjects.Products.Where(p => p.CompanyId != ProductResearchCompany).ToArray();
        var systems = OsProjects.Projects.Where(p => p.CompanyId != ProductResearchCompany).ToArray();
        var followUps = OsProjects.FollowUps.Where(p => p.CompanyId != ProductResearchCompany && p.Kind == OsWorkKind.MajorVersion).ToArray();
        var languageIds = languages.Select(p => p.LanguageId).ToHashSet(StringComparer.Ordinal);
        var systemIds = products.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        var tech = TechAvailability.CaptureSave();
        foreach (string direction in _rivalProductResearch.FinishedDirections.Where(d =>
            d.Contains("/language/", StringComparison.Ordinal) || d.Contains("/os/", StringComparison.Ordinal)))
            Add("finished-direction", direction);
        // Preserve scheduler order, as crew allocation uses stable order for simultaneous starts. Sort other evidence below.
        for (int i = 0; i < active.Length; i++)
        {
            var p = active[i];
            Add("active", new { Index = i, p.CompanyId, p.Id, p.Kind, p.DirectionId, p.StartedMonth, p.RequiredPersonMonths, p.CompletedPersonMonths,
                Contributors = p.F19Contributors.OrderBy(row => row.Key).ToArray() });
        }
        foreach (var p in languages) Add("language-project", p);
        foreach (var p in systems) Add("os-project", new { p.CompanyId, p.Id, p.Status, p.RequiredPersonYears, p.CompletedPersonYears, p.LastProgressMonth });
        foreach (var p in followUps) Add("os-follow-up", new { p.CompanyId, p.Id, p.ProductId, p.BaseMajorVersion, p.Version, p.CompletedPersonYears, p.LastProgressMonth });
        foreach (var os in products)
        {
            foreach (var v in os.Versions)
                Add("os-version", new { os.Id, os.CompanyId, os.License, v.Major, v.Patch, v.ReleasedMonth, v.DevelopmentWorkId,
                    v.Focus, v.Hardware, v.Drivers, v.Quality, v.SupportEndedMonth });
            foreach (var row in os.InstallsByHardware) Add("os-installs", new { os.Id, row.Key, row.Value });
        }
        foreach (var row in tech.Languages.Where(r => languageIds.Contains(r.Id))) Add("language-publication", row);
        foreach (var id in languageIds.OrderBy(id => id, StringComparer.Ordinal))
            if (!string.IsNullOrEmpty(id)) Add("language-versions", new { id, F11Commerce.Business(id).Versions });
        foreach (var row in tech.Systems.Where(r => systemIds.Contains(r.Id))) Add("os-publication", row);
        foreach (var row in tech.LanguageDeployments.Where(r => languageIds.Contains(r.Id))) Add("language-use", row);
        foreach (var row in tech.SystemDeployments.Where(r => systemIds.Contains(r.Id))) Add("os-use", row);
        if (systemIds.Count > 0)
            foreach (var row in HardwareDevelopment.HardwareSystemSales.Where(r => r.SystemId != null && systemIds.Contains(r.SystemId)))
                Add("os-adoption", new { row.SystemId, row.MajorVersion, row.HardwareId, row.HardwareOwner, row.Units, row.Month, row.OsInstallMonth });
        var work = active.Select(p => (p.CompanyId, p.Id)).Concat(languages.Select(p => (p.CompanyId, p.Id)))
            .Concat(systems.Select(p => (p.CompanyId, p.Id))).Concat(followUps.Select(p => (p.CompanyId, p.Id)))
            .Concat(products.SelectMany(p => p.Versions.Where(v => v.DevelopmentWorkId != null).Select(v => (p.CompanyId, Id: v.DevelopmentWorkId))));
        foreach (var group in work.ToLookup(p => p.CompanyId, p => p.Id))
        {
            if (!companies.TryGetValue(group.Key, out var studio)) continue;
            var ids = group.ToHashSet(StringComparer.Ordinal);
            var sources = ids.Select(id => "rival-research/" + id).ToHashSet(StringComparer.Ordinal);
            Add("wallet", new { Company = group.Key, studio.Wallet.Available });
            foreach (string id in ids) Add("loaded-cost", new { Company = group.Key, Id = id, Amount = ResearchCost(companies, group.Key, id) });
            foreach (var voucher in studio.CashCompany?.CashBook?.Vouchers ?? Enumerable.Empty<StudioCashVoucher>())
                if (sources.Contains(voucher.Source)) Add("payment", new { Company = group.Key, Voucher = voucher });
        }
        return rows.OrderBy(row => row, StringComparer.Ordinal).ToArray();
    }
}
#endif
