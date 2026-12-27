using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed record DriverModel(string Id, string Name, string OwnerId, IndustryDevice Form, IndustryHardwareBlueprint Board);
    private sealed record DriverResearchOption(OsProduct System, OsVersion Version, DriverModel Model,
        OsDriverSource Source, double PersonYears, double Interest);

#if DEBUG
    private static readonly bool DriverResearchReference = System.Environment.GetEnvironmentVariable("ECO_DRIVER_RESEARCH_REFERENCE") == "1";
    private static readonly bool DriverResearchTiming = System.Environment.GetEnvironmentVariable("ECO_DRIVER_RESEARCH_TIMING") == "1";
    private DriverResearchCounts _driverResearchCounts;

    private sealed class DriverResearchCounts
    {
        internal int IndexedCompanies, ReferenceCompanies, CatalogReads;
        internal long Pairs, OwnershipMatches, Authorizations, InterestCalculations, SalesRows;
    }

    private sealed class DriverResearchStage(RivalCloseMeasurement measurement) : IDisposable
    {
        private bool _finished;

        public void Dispose()
        {
            if (_finished) return;
            _finished = true;
            measurement.Dispose();
        }
    }

    private DriverResearchStage MeasureDriverResearchStage(string stage) => DriverResearchTiming && RivalCloseSample != null
        ? new(new RivalCloseMeasurement(stage, GameMonth)) : null;
#endif

    private sealed class DriverCatalog(Func<IEnumerable<DriverModel>> read)
    {
        private DriverModel[] _models;
        private ILookup<string, DriverModel> _owners;

        internal DriverModel[] Models => _models ??= OrderedDriverModels(read());
        internal IEnumerable<DriverModel> ForOwner(string owner) => (_owners ??= Models.ToLookup(model => model.OwnerId,
            StringComparer.Ordinal))[owner];

        internal void Invalidate()
        {
            _models = null;
            _owners = null;
        }
    }

    private static DriverModel[] OrderedDriverModels(IEnumerable<DriverModel> models) => models
        .DistinctBy(model => model.Id).OrderBy(model => model.Id, StringComparer.Ordinal).ToArray();

    private IEnumerable<IndustryChipProject> PublishedNewInstructionSets() => HardwareDevelopment.Chips.Where(chip =>
        chip.PublishedMonth <= GameMonth && chip.Spec.InstructionSet.Mode == IndustryInstructionSetMode.New);

    internal IndustryChipProject NewIsaForBlueprint(IndustryHardwareBlueprint board)
    {
        if (!HasIndustryCampaign || board?.ChipId == null) return null;
        var chip = HardwareDevelopment.Chips.Find(row => row.Id == board.ChipId);
        if (chip == null || F15ChipRules.PublicIsa(chip.Spec.InstructionSet.Id) != null) return chip;
        return HardwareDevelopment.Chips.Find(row => row.Spec.InstructionSet.Mode == IndustryInstructionSetMode.New &&
            row.Spec.InstructionSet.Id == chip.Spec.InstructionSet.Id);
    }

    internal bool NewIsaAllowsLanguage(IndustryHardwareBlueprint board, string languageId)
    {
        if (!HasIndustryCampaign || board?.ChipId == null) return true;
        var chip = HardwareDevelopment.Chips.Find(row => row.Id == board.ChipId);
        return chip?.PublishedMonth <= GameMonth && IsaLanguageReady(languageId, chip.Spec.InstructionSet.Id);
    }

    private (string Language, B08IsaTarget Isa)[] SharedBackendPool()
    {
        ulong seed = ReplayStreams?.Seed ?? 0UL;
        int salt = unchecked(GameMonth ^ (int)seed ^ (int)(seed >> 32));
        var targets = B08IsaTargets().OrderBy(t => SharedRivalPoolKey(t.Id, salt))
            .ThenBy(t => t.Id, StringComparer.Ordinal).Take(64).ToArray();
        return BackendPairs(targets).ToArray();
    }

    private IEnumerable<(string Language, B08IsaTarget Isa)> BackendPairs(IEnumerable<B08IsaTarget> targets)
    {
        var languages = TechAvailability.AvailableLanguageIds.Where(id => id != "ASM").Order(StringComparer.Ordinal).ToArray();
        if (languages.Length == 0) yield break;
        foreach (var isa in targets)
            if (IsaLanguageReady("ASM", isa.Id))
                foreach (string language in languages)
                    if (!IsaLanguageReady(language, isa.Id)) yield return (language, isa);
    }

    private IEnumerable<(string LanguageId, B08IsaTarget Isa, decimal PersonYears)> IsaBackendOptions(string companyId,
        IEnumerable<(string Language, B08IsaTarget Isa)> shared = null)
    {
        int year = CalendarYearAt(GameMonth), month = GameMonth % 12 + 1;
        foreach (var (language, isa) in shared ?? BackendPairs(B08IsaTargets().OrderBy(target => target.Id, StringComparer.Ordinal)))
        {
            if (!F11LanguageAllowed(companyId, language) ||
                !LanguageResearch.TryQuoteIsaTool(language, isa.Id, null, IsaExtension.None, isa.Difference, companyId, year, month, out var years)) continue;
            yield return (language, isa, years);
        }
    }

    internal IReadOnlyList<(string LanguageId, string IsaId, IsaToolComponent Component, IsaExtension Extensions, decimal PersonYears)>
        PlayerIsaToolOptions() => IsaToolOptions(ProductResearchCompany).ToArray();

    private IEnumerable<(string LanguageId, string IsaId, IsaToolComponent Component, IsaExtension Extensions, decimal PersonYears)>
        IsaToolOptions(string companyId)
    {
        int year = CalendarYearAt(GameMonth), month = GameMonth % 12 + 1;
        var supplement = LanguageResearch.Supplement;
        var parts = new[] { IsaToolComponent.Documentation, IsaToolComponent.Assembler, IsaToolComponent.Debugger };
        foreach (var isa in B08IsaTargets())
        {
            bool assembler = IsaLanguageReady("ASM", isa.Id);
            bool documented = assembler || supplement.HasCompletedIsaTool("ASM", isa.Id, IsaToolComponent.Documentation, year, month);
            foreach (var part in parts)
            {
                bool eligible = part switch
                {
                    IsaToolComponent.Documentation => !documented,
                    IsaToolComponent.Assembler => documented && !assembler,
                    _ => assembler && !BuiltinIsaReady(isa.Id) && !PublicIsaToolchainReady(isa.Id)
                };
                if (eligible && LanguageResearch.TryQuoteIsaTool("ASM", isa.Id, part, IsaExtension.None,
                    isa.Difference, companyId, year, month, out var years))
                    yield return ("ASM", isa.Id, part, IsaExtension.None, years);
            }
            if (!assembler) continue;
            var implemented = HardwareDevelopment.Chips.Where(chip => chip.PublishedMonth <= GameMonth &&
                chip.Spec.InstructionSet.Id == isa.Id).Aggregate(IsaExtension.None,
                (extensions, chip) => extensions | chip.Spec.InstructionSet.Extensions);
            foreach (var extension in Enum.GetValues<IsaExtension>().Where(extension => extension != IsaExtension.None &&
                (implemented & extension) != 0))
            foreach (var language in TechAvailability.AvailableLanguageIds.Order(StringComparer.Ordinal))
                if (IsaLanguageReady(language, isa.Id) && F11LanguageAllowed(companyId, language) &&
                    LanguageResearch.TryQuoteIsaTool(language, isa.Id, IsaToolComponent.ExtensionBackend, extension,
                        isa.Difference, companyId, year, month, out var years))
                    yield return (language, isa.Id, IsaToolComponent.ExtensionBackend, extension, years);
        }
    }

    internal bool TryStartPlayerIsaTool(string languageId, string isaId, IsaToolComponent component, IsaExtension extensions,
        out LanguageResearchProject project)
    {
        project = null;
        return CanStartPlayerProductResearch && TryStartIsaTool(ProductResearchCompany, languageId, isaId, component, extensions, out project);
    }

    private bool TryStartIsaTool(string companyId, string languageId, string isaId, IsaToolComponent component,
        IsaExtension extensions, out LanguageResearchProject project)
    {
        project = null;
        if (!IsaToolOptions(companyId).Any(row => row.LanguageId == languageId && row.IsaId == isaId &&
                row.Component == component && row.Extensions == extensions)) return false;
        var isa = B08IsaTargets().First(target => target.Id == isaId);
        return LanguageResearch.TryStartIsaTool(languageId, isaId, component, extensions, isa.Difference, companyId,
            CalendarYearAt(GameMonth), GameMonth % 12 + 1, out project);
    }

    // Chip designs with no reference difference use the fully new architecture estimate.
    private static decimal IsaBackendDifference(IndustryChipProject isa) =>
        isa.Spec.InstructionSet.Difference > 0 ? (decimal)isa.Spec.InstructionSet.Difference : 1m;

    internal bool TryStartPlayerIsaBackend(string languageId, string isaId, out LanguageResearchProject project)
    {
        project = null;
        return CanStartPlayerProductResearch && TryStartIsaBackend(ProductResearchCompany, languageId, isaId, out project);
    }

    private bool TryStartIsaBackend(string companyId, string languageId, string isaId, out LanguageResearchProject project)
    {
        project = null;
        var isa = IsaBackendOptions(companyId).FirstOrDefault(row => row.LanguageId == languageId && row.Isa.Id == isaId).Isa;
        return isa != null && LanguageResearch.TryStartIsaBackend(languageId, isaId, isa.Difference, companyId,
            CalendarYearAt(GameMonth), GameMonth % 12 + 1, out project);
    }

    private static string OsPendingHardwareId(IndustrySystemDesignProject project) => "board/" + project.Id;

    // Board projects retain their research identity after they receive a retail SKU.
    private IEnumerable<DriverModel> PublishedDriverModels()
    {
        foreach (var model in HardwarePreparationDriverModels()) yield return model;
        foreach (var product in Hardware.Products.Where(p => !p.Retired))
            yield return new(RivalHardwareId(product), product.Name, ProductResearchCompany, product.Blueprint.Form, product.Blueprint);
        foreach (var project in HardwareDevelopment.Systems)
        {
            if (project.ProductId is int id && Hardware.Products.Find(p => p.Id == id) is not { Retired: false }) continue;
            var board = OsHardwareBlueprint(OsPendingHardwareId(project));
            if (board != null) yield return new(OsPendingHardwareId(project), project.Name, project.OwnerId, board.Form, board);
        }
        var studios = RivalResearchStudios().Values.GroupBy(s => s.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        foreach (var maker in MarketRivals.Firms.Where(IndependentRival))
        {
            if (!studios.TryGetValue(maker.Name, out var studio) || !studio.IsOperating || ControlsCorporateStudio(studio)) continue;
            string owner = CompetitorAI.IndustryStudioId(studio);
            var models = maker.Manufacturing?.Models;
            if (models != null)
                foreach (var model in models.Where(model => !model.Retired))
                    yield return new(RivalRegionalModel(maker, model), model.Name, owner, model.Blueprint.Form, model.Blueprint);
            foreach (var quarter in maker.ShippedModels.Keys.Order())
            {
                if (models?.Any(model => model.Id == quarter + 1) == true) continue;
                var board = RivalModelBlueprint(maker, quarter);
                if (board != null) yield return new(RivalMarketModelId(maker.Name, quarter), maker.Name + " / " + quarter, owner, board.Form, board);
            }
        }
    }

    private bool OsDriverAuthorized(OsProduct product, OsVersion version, DriverModel model, int month)
    {
        if (version == null || version.SupportEndedMonth <= month || model == null) return false;
        var target = OsTargetFromBlueprint(model.Id, model.Board);
        if (target == null || model.Board.ChipId != null && target.CpuFamily == null ||
            !product.CanAdaptToHardware(target, version.Major)) return false;
        if (product.CompanyId == model.OwnerId) return true;
        if (!OemDriverDocumentationAvailable(product, version)) return false;
        string form = MarketForm(model.Form).ToString();
        var preparation = Industry.HardwareVenturePreparations.GetValueOrDefault(model.Name);
        if (preparation?.Model == model.Id) {
            var market = new PressureMarketKey(preparation.Region, form, "system");
            return !preparation.Failed && preparation.SystemId == product.Id && preparation.Major == version.Major &&
                QuoteOsChannel(product, version.Major, model.Id, RivalTechCompany(preparation.Maker),
                    OsDistributionChannel.Oem, market, month, model.Board, forAdaptation: true) != null;
        }
        return RegionalMarket.Regions.Any(region => OsBuyerChannels(MarketBuyer.Manufacturer).Any(channel =>
            QuoteOsChannel(product, version.Major, model.Id, model.OwnerId, channel, new(region, form, "system"), month,
                model.Board, forAdaptation: true) != null));
    }

    private static double DriverPersonYears(IndustryDevice form) => form switch
    {
        IndustryDevice.Peripheral => .5,
        IndustryDevice.GraphicsCard or IndustryDevice.BaseStation => 3,
        _ => 1.5
    };

    private double DriverResearchInterest(OsProduct product, OsVersion version, string maker, MarketDeviceForm form, OsMakerPersonality personality)
    {
#if DEBUG
        using var timing = MeasureDriverResearchStage("Rival.Research.Driver.Interest");
        if (_driverResearchCounts is { } counts)
        {
            counts.InterestCalculations++;
            counts.SalesRows += (long)RegionalMarket.Regions.Count * HardwareDevelopment.HardwareSystemSales.Count;
        }
#endif
        double best = 0;
        foreach (string region in RegionalMarket.Regions)
        {
            var sales = HardwareDevelopment.HardwareSystemSales.Where(sale => sale.Month < GameMonth &&
                sale.Region == region && MarketForm(sale.Form) == form);
            double devices = 0, installed = 0;
            foreach (var sale in sales)
            {
                double active = sale.Units * MarketDeviceLife.Retention(form, 0, GameMonth - sale.Month);
                devices += active;
                var installation = sale.InstallAt(GameMonth - 1);
                if (installation.SystemId == product.Id && installation.MajorVersion == version.Major) installed += active;
            }
            var market = new PressureMarketKey(region, form.ToString(), "system");
            best = Math.Max(best, B06OsDriverInterest(product, version, maker, market, GameMonth,
                (long)Math.Min(installed, devices), (long)devices, personality));
        }
        return best;
    }

    private void RecordDriverMarketInstall(string system, int month, PressureMarketKey market, long units)
    {
        if (market == null || string.IsNullOrWhiteSpace(market.RegionId) ||
            !Enum.TryParse<MarketDeviceForm>(market.DeviceForm, out var form)) return;
        var installs = OsProjects.DriverMarketInstalls;
        int index = installs.FindLastIndex(row => row.Month == month && row.SystemId == system &&
            row.Region == market.RegionId && row.Form == form);
        if (index < 0) installs.Add(new(system, month, market.RegionId, form, units));
        else installs[index] = installs[index] with { Units = installs[index].Units + units };
    }

    private DriverCatalog ReadPlanningDriverCatalog()
    {
        return new(() =>
        {
#if DEBUG
            using var sample = MeasureDriverResearchStage("Rival.Research.Driver.Catalog");
            if (_driverResearchCounts != null) _driverResearchCounts.CatalogReads++;
#endif
            return PublishedDriverModels().ToArray();
        });
    }

    private IEnumerable<DriverResearchOption> DriverResearchOptions(string companyId, OsMakerPersonality? personality = null,
        DriverCatalog catalog = null, Func<IEnumerable<DriverModel>> readModels = null)
    {
        DriverModel[] models;
#if DEBUG
        var counts = _driverResearchCounts;
        if (counts != null)
        {
            if (catalog != null) counts.IndexedCompanies++;
            else { counts.ReferenceCompanies++; counts.CatalogReads++; }
        }
        using (MeasureDriverResearchStage("Rival.Research.Driver.CatalogLookup"))
#endif
            models = catalog?.Models ?? OrderedDriverModels(readModels == null ? PublishedDriverModels() : readModels());
        var interestByMarket = new Dictionary<(string System, int Major, MarketDeviceForm Form), double>();
        foreach (var product in OsProjects.Products.OrderBy(product => product.Id, StringComparer.Ordinal))
        {
            bool isAuthor = companyId == product.CompanyId;
            var relevant = catalog != null && !isAuthor ? catalog.ForOwner(companyId) : models;
            foreach (var version in product.Versions.Where(version => !version.SupportEndedMonth.HasValue))
            foreach (var model in relevant)
            {
#if DEBUG
                if (counts != null) counts.Pairs++;
#endif
                if (!isAuthor && companyId != model.OwnerId) continue;
#if DEBUG
                if (counts != null) counts.OwnershipMatches++;
#endif
                if (version.Drivers.Any(driver => driver.HardwareId == model.Id) ||
                    OsProjects.FollowUps.Any(work => work.ProductId == product.Id && work.BaseMajorVersion == version.Major &&
                        work.Driver?.HardwareId == model.Id)) continue;
                var target = OsTargetFromBlueprint(model.Id, model.Board);
                bool authorized;
#if DEBUG
                if (counts != null) counts.Authorizations++;
                using (MeasureDriverResearchStage("Rival.Research.Driver.Authorization"))
#endif
                    authorized = isAuthor ? target != null && (model.Board.ChipId == null || target.CpuFamily != null) &&
                        product.CanAdaptToHardware(target, version.Major) : OsDriverAuthorized(product, version, model, GameMonth);
                if (!authorized) continue;
                var source = isAuthor ? OsDriverSource.SystemAuthor : OsDriverSource.HardwareMaker;
                double interest = 1;
                if (!isAuthor && personality.HasValue)
                {
                    var market = (product.Id, version.Major, Form: MarketForm(model.Form));
                    if (!interestByMarket.TryGetValue(market, out interest))
                    {
                        interest = DriverResearchInterest(product, version, companyId, market.Form, personality.Value);
                        interestByMarket.Add(market, interest);
                    }
                }
                if (interest > 0) yield return new(product, version, model, source,
                    version.Design is { } design ? OsProjectRules.DriverPersonYears(design, target) : DriverPersonYears(model.Form), interest);
            }
        }
    }

    internal bool TryStartPlayerOsDriver(string osId, int major, string hardwareId, OsDriverSource source)
    {
        if (!CanStartPlayerProductResearch) return false;
        var option = DriverResearchOptions(ProductResearchCompany).FirstOrDefault(row => row.System.Id == osId &&
            row.Version.Major == major && row.Model.Id == hardwareId && row.Source == source);
        return option != null && StartDriverResearch(ProductResearchCompany, option, (double)PlayerResearchWage()) != null;
    }

    private static string DriverResearchId(DriverResearchOption option) =>
        DriverResearchId(option.System.Id, option.Version.Major, option.Model.Id);

    private static string DriverResearchId(string systemId, int major, string modelId) =>
        FormattableString.Invariant($"driver/{systemId.Length}:{systemId}/{major}/{modelId}");

    private string StartDriverResearch(string companyId, DriverResearchOption option, double wage)
    {
        string id = DriverResearchId(option);
        return OsProjects.TryStartDriver(companyId, option.System.Id, option.Version.Major, id, option.Model.Id,
            option.Model.OwnerId, option.Source, 65, option.PersonYears, OsProjectRules.CostPerPersonYear(wage),
            OsTargetFromBlueprint(option.Model.Id, option.Model.Board)) ? id : null;
    }

    private bool MayAdvanceOsDriver(string companyId, OsWorkRequest request, int month)
    {
        if (request.Kind != OsWorkKind.Driver) return true;
        var product = OsProjects.FindProduct(request.ProductId);
        var work = OsProjects.FollowUps.Find(entry => entry.Id == request.WorkId);
        if (product == null || work?.Driver == null || product.FindVersion(work.BaseMajorVersion) is not { } version) return false;
        var model = PublishedDriverModels().FirstOrDefault(row => row.Id == work.Driver.HardwareId);
        if (model == null) return work.DriverTarget == null && B06OsLicenseAllowed(product, version, companyId, month, null);
        var actual = OsTargetFromBlueprint(model.Id, model.Board);
        if (actual == null || model.Board.ChipId != null && actual.CpuFamily == null ||
            work.DriverTarget != null && !OsProjectRules.MatchesHardwareIsa(work.DriverTarget, actual)) return false;
        return product.CompanyId == companyId ? product.CanAdaptToHardware(actual, version.Major) :
            model.OwnerId == companyId && OsDriverAuthorized(product, version, model, month);
    }

    internal static string IsaDriverText(string zh, string en, string ar) =>
        Loc.IsRTL ? ar : Loc.UiText(zh, en);

    internal void BuildIsaAndDriverResearch(Container card, Action<Action> act)
    {
        void Options<T>(string title, T[] choices, Func<T, string> label, Action<T> start)
        {
            if (choices.Length == 0) return;
            var line = WorkspaceUi.Actions();
            card.AddChild(line);
            var pick = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                AccessibilityName = title };
            foreach (var row in choices) pick.AddItem(label(row));
            pick.Select(0);
            line.AddChild(pick);
            line.AddChild(WorkspaceUi.ActionButton(title, () =>
            {
                if (pick.Selected >= 0 && pick.Selected < choices.Length) act(() => start(choices[pick.Selected]));
            }));
        }

        U05Driver(card, act);
        string LanguageName(string id) => TechHistoryCatalog.Current.FindLanguage(id) is { } historic ? Loc.Tr(historic.NameKey) :
            LanguageResearch.Supplement.FindPublishedLanguage(id)?.Plan?.Name ?? id;
        string Work(double years) => string.Format(IsaDriverText("{0:0.##} 人年", "{0:0.##} person-years", "{0:0.##} سنة عمل"), years);
        Options(IsaDriverText("立项研发 ISA 后端", "Start ISA backend research", "بدء تطوير الواجهة الخلفية لمجموعة التعليمات"),
            IsaBackendOptions(ProductResearchCompany).ToArray(),
            row => $"{LanguageName(row.LanguageId)} · {row.Isa.Name} · {Work((double)row.PersonYears)}",
            row => TryStartPlayerIsaBackend(row.LanguageId, row.Isa.Id, out _));
        var isaNames = B08IsaTargets().DistinctBy(t => t.Id).ToDictionary(t => t.Id, t => t.Name);
        string IsaName(string id) => isaNames.GetValueOrDefault(id) ?? id;
        string ToolLabel(IsaToolComponent? component, IsaExtension extensions) => component switch
        {
            IsaToolComponent.Documentation => IsaDriverText("指令集文档", "ISA documentation", "توثيق مجموعة التعليمات"),
            IsaToolComponent.Assembler => IsaDriverText("汇编器", "Assembler", "المجمّع"),
            IsaToolComponent.Debugger => IsaDriverText("调试器", "Debugger", "مصحح الأخطاء"),
            IsaToolComponent.ExtensionBackend => IsaDriverText("扩展后端", "Extension backend", "واجهة التوسعة الخلفية") + " · " + (extensions switch
            {
                IsaExtension.FloatingPoint => IsaDriverText("浮点", "Floating point", "الفاصلة العائمة"),
                IsaExtension.Vector => IsaDriverText("向量", "Vector", "المتجهات"),
                IsaExtension.Crypto => IsaDriverText("加密", "Crypto", "التشفير"),
                _ => extensions.ToString()
            }),
            _ => IsaDriverText("ISA 后端", "ISA backend", "الواجهة الخلفية لمجموعة التعليمات")
        };
        Options(IsaDriverText("立项研发 ISA 工具", "Start ISA tool research", "بدء تطوير أدوات مجموعة التعليمات"),
            PlayerIsaToolOptions().ToArray(),
            row => $"{IsaName(row.IsaId)} · {LanguageName(row.LanguageId)} · {ToolLabel(row.Component, row.Extensions)} · {Work((double)row.PersonYears)}",
            row => TryStartPlayerIsaTool(row.LanguageId, row.IsaId, row.Component, row.Extensions, out _));
        Options(IsaDriverText("立项研发驱动", "Start driver research", "بدء تطوير برنامج تشغيل"),
            DriverResearchOptions(ProductResearchCompany).ToArray(),
            row => $"{row.System.Name} {row.Version.Number} · {row.Model.Name} · {Work(row.PersonYears)}",
            row => TryStartPlayerOsDriver(row.System.Id, row.Version.Major, row.Model.Id, row.Source));
        foreach (var project in LanguageResearch.Projects.Where(row => row.CompanyId == ProductResearchCompany &&
            row.IsActive && row.ToolPlan?.TargetInstructionSetId != null))
        {
            var plan = project.ToolPlan;
            card.AddChild(WorkspaceUi.Text($"{LanguageName(project.LanguageId)} · {IsaName(plan.TargetInstructionSetId)} · " +
                $"{ToolLabel(plan.IsaComponent, plan.RequiredExtensions)} · " +
                $"{project.CompletedPersonMonths:0.##}/{project.RequiredPersonMonths:0.##} " +
                IsaDriverText("人月", "person-months", "شهر عمل")));
        }
        var models = PublishedDriverModels().DistinctBy(model => model.Id).ToDictionary(model => model.Id, StringComparer.Ordinal);
        foreach (var driver in OsProjects.FollowUps.Where(work => work.CompanyId == ProductResearchCompany && work.Kind == OsWorkKind.Driver))
            card.AddChild(WorkspaceUi.Text($"{OsProjects.FindProduct(driver.ProductId)?.Name} {driver.BaseMajorVersion} · " +
                $"{models.GetValueOrDefault(driver.Driver.HardwareId)?.Name ?? driver.Driver.HardwareId} · " +
                $"{driver.CompletedPersonYears:0.##}/{Work(driver.RequiredPersonYears)}"));
    }
}
