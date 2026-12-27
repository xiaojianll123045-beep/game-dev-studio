using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal static string SoftwareText(string zh, string en, string ar) => Loc.CurrentLangCode == "ar" ? ar : BusinessText(zh, en);

    internal static CheckBox ProductToggle(Container parent, string text, bool selected)
    {
        var toggle = new CheckBox { Text = text, ButtonPressed = selected };
        Theme.StyleToggle(toggle, DeskInk);
        parent.AddChild(toggle);
        return toggle;
    }

    private static OptionButton SoftwareLocalizedPick(VBoxContainer page, string label, string[] options, int selected, Action<int> change) =>
        SoftwarePick(page, label, label, options, selected, change);

    private static void FillSoftwareOptions(OptionButton picker, IReadOnlyList<WizardTechnology.Option> rows, int selected)
    {
        picker.Clear();
        foreach (var row in rows)
        {
            picker.AddItem(row.Label);
            int index = picker.ItemCount - 1;
            picker.SetItemDisabled(index, !row.Enabled);
            picker.GetPopup().SetItemTooltip(index, row.Reason ?? row.Label);
        }
        if (selected >= 0) picker.Select(selected);
        picker.TooltipText = selected >= 0 ? rows[selected].Reason ?? rows[selected].Label : string.Join("\n", rows.Select(row => row.Reason).Where(reason => reason != null).Distinct());
        picker.Disabled = !rows.Any(row => row.Enabled);
    }

    private IEnumerable<WizardTechnology.Option> SoftwareSystems(WizardTechnology technology, SoftwareLinePlan plan) =>
        VersionedSoftwareSystems(technology, plan).Where(row => row.Target == SoftwareCurrentSystem(row.Target.SystemId))
            .Select(row => row.Option);

    private IEnumerable<(SoftwareSystemSupport Target, WizardTechnology.Option Option)> VersionedSoftwareSystems(WizardTechnology technology, SoftwareLinePlan plan)
    {
        var catalog = TechHistoryCatalog.Current;
        var historical = catalog.Systems.Where(system => TechAvailability.IsSystemAvailable(system.Id)).Select(system => (system.Id, Label: Loc.Tr(system.NameKey)));
        var custom = OsProjects.Products.Where(product => catalog.FindSystem(product.Id) == null && product.LatestVersion != null && TechAvailability.IsSystemAvailable(product.Id))
            .Select(product => (product.Id, Label: product.Name));
        string engineLabel = technology.SoftwareEngines(plan.LanguageId).FirstOrDefault(row => row.Id == plan.EngineId)?.Label ??
            (catalog.FindEngineVersion(plan.EngineVersionId ?? "") is { } entry ? Loc.Tr(entry.NameKey) : technology.EngineDisplayName(plan.EngineId));
        var market = TechMarket.Capture(this);
        foreach (var system in historical.Concat(custom).OrderByDescending(s => market.SystemUnits(s.Id)).ThenBy(s => s.Id, StringComparer.Ordinal))
        foreach (var version in EcosystemDevelopmentRoutes(system.Id, GameMonth).Reverse())
        {
            var coverage = SoftwareDevelopmentCoverage(plan, new[] { version });
            string language = coverage.GetValueOrDefault(system.Id) ?? plan.LanguageId;
            var target = technology.EcosystemSoftwareTarget(language, plan.EngineId, version);
            var estimate = ProjectAdaptationRules.Classify(language, plan.EngineId, target);
            bool licensed = B06SoftwareCanUse(ProductResearchCompany, system.Id, language, version.MajorVersion);
            string label = $"{U04SystemName(version)} · {market.SystemUnits(system.Id):N0}";
            bool permitted = FixF10OsPermission(version) >= plan.RequiredSystemPermission;
            string reason = !permitted ? U04PermissionReason(version, plan.RequiredSystemPermission) :
                !licensed ? Loc.Tr("fix.f10.technology") :
                !B05SoftwareSystemReady(ProductResearchCompany, system.Id) ? Loc.Tr("r2.b05.system_deployment") :
                !HasSoftwarePlatformSdk(ProductResearchCompany, version) ? Loc.Tr(SdkRequired) : null;
            var option = reason != null ? new WizardTechnology.Option(system.Id, label, reason, false, target) :
                technology.U04SoftwareRow(plan, system.Id, label, estimate.CanSelect ? null : estimate.ReasonKeys[0], engineLabel) with { AdaptationTarget = target };
            if (option.Enabled && !coverage.ContainsKey(system.Id))
                option = option with { Enabled = false, Reason = Loc.Tr("fix.f10.technology") };
            yield return (version, option);
        }
    }

    private SoftwareSystemSupport SoftwareCurrentSystem(string id) => new(id, OsProjects.FindProduct(id)?.LatestVersion?.Major ?? 0);

    private AdaptationProjectSize SoftwareAdaptationSize(SoftwareProject plan) => new(
        Enumerable.Range(0, 3).Average(stage => SoftwareProductLine.BaseProjectDays(plan, stage)) / 30,
        Math.Max(1, SoftwareLeadRoster().Count()), AdaptationProductKind.Software);

    private Func<bool> U04PlanRoutes(VBoxContainer page, OptionButton categoryPicker, SoftwareProject plan, Action refresh,
        out Func<SoftwareAdaptationTarget[]> getRoutes, bool mainProject)
    {
        var technology = new WizardTechnology(this);
        var line = plan.ProductLine;
        var languageRows = technology.Languages().ToArray();
        if (mainProject) U04Deployment(U04Section(page, "SDK", "Deployment"), languageRows);
        WizardTechnology.Option[] engineRows = [];
        (SoftwareSystemSupport Target, WizardTechnology.Option Option)[] systemRows = [];
        var main = line.Targets.FirstOrDefault();
        var program = SoftwareLocalizedPick(page, SoftwareText("首选语言", "Primary language", "اللغة الأساسية"), [], -1, _ => { });
        var reserves = WorkspaceUi.Actions();
        page.AddChild(reserves);
        line.ReserveLanguageIds ??= new();
        var compatible = ProductToggle(page, SoftwareText("仅兼容系统 · 按活跃设备排序", "Compatible only · by active devices", "الأنظمة المتوافقة فقط حسب الأجهزة النشطة"), false);
        var engine = SoftwareLocalizedPick(page, SoftwareText("引擎", "Engine", "المحرك"), [], -1, _ => { });
        var system = SoftwareLocalizedPick(page, SoftwareText("主操作系统", "Primary operating system", "نظام التشغيل الأساسي"), [], -1, _ => { });
        var additional = U04Section(page, Loc.Tr("industry.tab.os"), "Routes");
        var teams = U04LaunchCrews.GetOrCreateValue(plan);
        var routeQuote = BusinessLabel(page, "", "");
        var assignments = BusinessLabel(page, "", "");
        SoftwareAdaptationTarget[] Routes() => line.Targets.Select((target, index) =>
            FixF10Route(target, index == 0, index == 0 ? 0 : teams.GetValueOrDefault(target.SystemId))).ToArray();
        getRoutes = Routes;
        var clients = line.B04ClientLanguages?.ToList() ?? new List<B04ToolLanguage>();
        var clientQuote = BusinessLabel(page, "", "");
        void RouteChanged()
        {
            clientQuote.Visible = plan.Genre == (int)SoftwareCategory.DeveloperTools;
            if (clientQuote.Visible)
            {
                line.B04ClientLanguages = clients.ToList();
                var price = B04PreviewToolLanguages(plan, clients);
                clientQuote.Text = clients.Count == 0 ? SoftwareText("请选择客户语言和版本。", "Select a customer language and version.", "اختر لغة العميل وإصدارها.") :
                    price.DisabledReason ?? $"{Loc.Tr("rival.research.language")} · ¥{price.Cost:N0}";
            }
            else line.B04ClientLanguages = null;
            var quote = PreviewSoftwareLaunchRoutes(plan, Routes());
            assignments.Text = string.Join(" · ", line.Targets.Select(t => $"{U04SystemName(t)} → {languageRows.FirstOrDefault(l => l.Id == quote.TargetLanguages?.GetValueOrDefault(t.SystemId))?.Label ?? "—"}"));
            routeQuote.Text = quote.BlockReason ?? $"{U04Text("duration")} · {quote.Estimate.MainProjectMonths:N1} / {quote.Estimate.TotalMonths:N1} {Loc.Tr("ui.month_unit")}";
            refresh();
        }
        var previousCategory = (SoftwareCategory)plan.Genre;
        var tools = Enum.GetValues<SoftwareTool>().Skip(1).ToArray();
        var tool = SoftwareLocalizedPick(page, SoftwareText("工具类型", "Tool type", "نوع الأداة"),
            tools.Select(value => Loc.Tr(value == SoftwareTool.IntegratedEnvironment ? "fix.f11.ide" : "software.line.tool." + value)).ToArray(), Math.Max(0, Array.IndexOf(tools, line.Tool)), _ => { });
        var clientLanguages = U04Section(page, SoftwareText("客户语言与主版本（可多选）", "Customer languages and major versions", "لغات العملاء والإصدارات الرئيسية"), "ClientLanguages");
        var clientChoices = WorkspaceUi.Actions();
        clientLanguages.AddChild(clientChoices);
        foreach (var languageRow in languageRows)
        foreach (int major in Enumerable.Range(1, F11Latest(languageRow.Id).Major).Reverse())
        {
            var client = new B04ToolLanguage(languageRow.Id, major);
            ProductToggle(clientChoices, $"{languageRow.Label} v{major}", clients.Contains(client)).Toggled += on =>
            {
                if (on) clients.Add(client); else clients.Remove(client);
                RouteChanged();
            };
        }
        Action specs = () => { };
        specs = U04PlanSpecs(U04Section(page, U04Text("permission") + " / CPU / IDE", "Specs"), plan, () => RefreshSystems());
        tool.ItemSelected += _ => UpdateCategory();
        program.Name = "U04Language";
        system.Name = "U04MainSystem";
        tool.Name = "U04Tool";
        if (categoryPicker != null) categoryPicker.Name = "U04Category";
        void DrawReserves()
        {
            WorkspaceUi.Clear(reserves);
            reserves.AddChild(WorkspaceUi.Text(SoftwareText("预备语言（自动分配）", "Reserve languages (automatic)", "اللغات الاحتياطية (تلقائي)")));
            line.ReserveLanguageIds.RemoveAll(id => id == line.LanguageId || !languageRows.Any(r => r.Id == id && r.Enabled));
            foreach (var row in languageRows.Where(r => r.Enabled && r.Id != line.LanguageId))
            {
                var check = ProductToggle(reserves, row.Label, line.ReserveLanguageIds.Contains(row.Id));
                check.Toggled += on => { if (on) line.ReserveLanguageIds.Add(row.Id); else line.ReserveLanguageIds.Remove(row.Id); RefreshSystems(); };
            }
        }
        compatible.Toggled += _ => RefreshSystems();
        program.ItemSelected += index => { line.LanguageId = languageRows[(int)index].Id; DrawReserves(); RefreshEngines(); };
        engine.ItemSelected += index => { line.EngineId = engineRows[(int)index].Id; RefreshSystems(); };
        system.ItemSelected += index => { main = systemRows[(int)index].Target; RefreshSecondary(); };
        var position = new[] { SoftwareText("低", "Low", "منخفض"), SoftwareText("一致", "Parity", "موحّد"), SoftwareText("高", "High", "مرتفع") };
        SoftwareLocalizedPick(page, SoftwareText("地区定价档", "Regional pricing tier", "فئة التسعير الإقليمي"), position,
            (int)line.RegionalPrice, index => { line.PriceBand = index; line.RegionalPrice = (RegionalPriceTier)index; refresh(); });

        void RefreshSecondary()
        {
            var selected = line.Targets.Select(t => (t.SystemId, t.MajorVersion)).ToHashSet();
            line.Targets = main == null ? new() : new() { main };
            WorkspaceUi.Clear(additional);
            foreach (var group in systemRows.Where(row => row.Target.SystemId != main?.SystemId).GroupBy(row => row.Target.SystemId))
            {
                var choice = group.FirstOrDefault(row => row.Option.Enabled && selected.Contains((row.Target.SystemId, row.Target.MajorVersion)));
                if (choice.Target == null) choice = group.FirstOrDefault(row => row.Option.Enabled);
                if (choice.Target == null) choice = group.First();
                var (target, row) = choice;
                bool keep = main != null && selected.Contains((target.SystemId, target.MajorVersion)) && row.Enabled;
                if (keep) line.Targets.Add(target);
                var check = new CheckBox { Text = row.Label, ButtonPressed = keep, Disabled = !row.Enabled || main == null, TooltipText = row.Reason ?? row.Label };
                Theme.StyleToggle(check, DeskInk);
                additional.AddChild(check);
                var versions = group.ToArray();
                if (versions.Length > 1)
                {
                    var version = U05Picker(additional, Array.Empty<string>(), U04SystemName(target));
                    StyleBusinessPicker(version);
                    FillSoftwareOptions(version, versions.Select(v => v.Option).ToArray(), Array.IndexOf(versions, choice));
                    version.ItemSelected += i =>
                    {
                        line.Targets.Remove(target);
                        line.Targets.Add(versions[(int)i].Target);
                        RefreshSecondary();
                    };
                }
                string assigned = SoftwareDevelopmentCoverage(line, new[] { target }).GetValueOrDefault(target.SystemId) ?? line.LanguageId;
                bool rewrite = assigned != line.LanguageId || ProjectAdaptationRules.Classify(assigned, line.EngineId, row.AdaptationTarget).Status == AdaptationStatus.Rewrite;
                if (!rewrite || !keep) teams.Remove(row.Id);
                SpinBox crew = null;
                if (rewrite)
                {
                    string caption = Loc.Tr(ProjectAdaptationRules.IndependentRewriteOptionKey);
                    crew = SoftwareNumber(additional, caption, caption, 0, SoftwareLeadRoster().Count(), teams.GetValueOrDefault(row.Id), value => { teams[row.Id] = value; RouteChanged(); });
                    crew.GetParent<Control>().Visible = keep;
                }
                check.Toggled += enabled =>
                {
                    if (enabled) line.Targets.Add(target); else { line.Targets.Remove(target); teams.Remove(row.Id); crew?.SetValueNoSignal(0); }
                    if (crew != null) crew.GetParent<Control>().Visible = enabled;
                    specs();
                    RouteChanged();
                };
            }
            specs();
            RouteChanged();
        }
        void RefreshSystems()
        {
            line.EngineVersionId = technology.SoftwareEngineVersion(line.EngineId);
            systemRows = VersionedSoftwareSystems(technology, line).Where(r => !compatible.ButtonPressed || r.Option.Enabled).ToArray();
            int index = Array.FindIndex(systemRows, row => row.Target.SystemId == main?.SystemId && row.Target.MajorVersion == main?.MajorVersion && row.Option.Enabled);
            if (index < 0) index = Array.FindIndex(systemRows, row => row.Option.Enabled);
            main = index < 0 ? null : systemRows[index].Target;
            FillSoftwareOptions(system, systemRows.Select(row => row.Option).ToArray(), index);
            RefreshSecondary();
        }
        void RefreshEngines()
        {
            engineRows = technology.SoftwareEngines(line.LanguageId).ToArray();
            UpdateCategory();
        }
        void UpdateCategory()
        {
            var category = (SoftwareCategory)plan.Genre;
            bool development = category == SoftwareCategory.DeveloperTools;
            if (category == SoftwareCategory.SystemTools && previousCategory != category) line.RequiredSystemPermission = FixF10SoftwareBalance.Current.DefaultSystemPermission;
            previousCategory = category;
            if (category != SoftwareCategory.SystemTools) line.RequiredSystemPermission = 0;
            clientLanguages.Visible = development;
            line.Tool = development ? tools[Math.Max(0, tool.Selected)] : SoftwareTool.None;
            tool.GetParent<Control>().Visible = development;
            var available = engineRows.Select(row => row.Id == null && !SoftwareProductLine.AllowsNoEngine(category) ? row with { Enabled = false } : row).ToArray();
            int index = Array.FindIndex(available, row => row.Id == line.EngineId && row.Enabled);
            if (index < 0) index = Array.FindIndex(available, row => row.Enabled);
            line.EngineId = index < 0 ? null : available[index].Id;
            FillSoftwareOptions(engine, available, index);
            RefreshSystems();
        }
        int language = Array.FindIndex(languageRows, row => row.Id == line.LanguageId && row.Enabled);
        if (language < 0) language = Array.FindIndex(languageRows, row => row.Enabled);
        FillSoftwareOptions(program, languageRows, language);
        line.LanguageId = language < 0 ? "" : languageRows[language].Id;
        DrawReserves();
        if (categoryPicker != null) categoryPicker.ItemSelected += _ => UpdateCategory();
        RefreshEngines();
        U04FormatFields(page, plan, languageRows);
        if (mainProject) U04Tenders(page, plan, Routes);
        return () => (plan.Genre != (int)SoftwareCategory.DeveloperTools || B04ConfigureToolLanguages(plan, clients)) &&
            TryStartSoftwareLaunchRoutes(plan, Routes());
    }

    private Action AddSoftwareLineUpdates(VBoxContainer page, SoftwareRelease release)
    {
        var line = release.ProductLine;
        if (line == null) return () => { };
        U05SoftwareStore(page, release, action => { action(); ShowSoftwareRelease(release); });
        var plan = release.Plan;
        var technology = new WizardTechnology(this);
        var market = TechMarket.Capture(this);
        var options = TechAvailability.AvailableSystemIds.Distinct().OrderByDescending(id => market.SystemUnits(id))
            .SelectMany(id => EcosystemDevelopmentRoutes(id, GameMonth).Reverse())
            .Where(target => !SoftwareCanRunOn(release, target)).Select(target =>
            {
                var preview = QuoteReleasedSoftwarePort(release, null, FixF10Route(target, false), SoftwareAdaptationSize(plan), PersonMonthRate());
                string label = $"{U04SystemName(target)} · {market.SystemUnits(target.SystemId):N0}";
                return (Target: target, Option: new WizardTechnology.Option(target.SystemId, label, null, preview.Days > 0));
            }).ToArray();
        int choice = Array.FindIndex(options, row => row.Option.Enabled);
        Action refreshPort = () => { };
        var systems = SoftwareLocalizedPick(page, SoftwareText("移植目标", "Port target", "النظام المستهدف للنقل"), [], -1,
            index => { choice = index; refreshPort(); });
        FillSoftwareOptions(systems, options.Select(row => row.Option).ToArray(), choice);
        var quoteLabel = BusinessLabel(page, "", "");
        SoftwareAdaptationTarget Target() => FixF10Route(options[choice].Target, false);
        IAdaptationMatrix Matrix() => technology.VersionedSoftwareMatrix(plan.ProductLine.EngineId, new[] { options[choice].Target }, plan.ProductLine.EngineVersionId);
        decimal PersonMonthRate() => LanguageResearchNumbers.PersonMonthCost((decimal)SoftwareLeadRoster()
            .Select(employee => employee.Salary).DefaultIfEmpty(8000).Average());
        var port = BusinessButton(page, "", "", () =>
        {
            if (choice < 0 || !options[choice].Option.Enabled) return;
            if (TryAdaptReleasedSoftware(release, Matrix(), Target(),
                SoftwareAdaptationSize(plan), PersonMonthRate())) ShowSoftwareRelease(release);
            else refreshPort();
        });
        port.Text = SoftwareText("立项移植", "Start port", "بدء مشروع النقل");
        refreshPort = () =>
        {
            var quote = choice >= 0 && options[choice].Option.Enabled
                ? QuoteReleasedSoftwarePort(release, Matrix(), Target(), SoftwareAdaptationSize(plan), PersonMonthRate()) : default;
             bool licensed = quote.Route != null;
            bool affordable = _res.Money >= quote.Cost;
             port.Disabled = quote.Days == 0 || !licensed || !affordable || SoftwareUpdateReserved(release) ||
                line.Retired || IndustryServiceLifeSoftwareEnded(plan.DesktopId);
             quoteLabel.Text = quote.Days == 0 || !licensed
                ? SoftwareText("当前没有可立项的移植目标。", "No port is available for the selected target.", "لا يتوفر مشروع نقل للنظام المحدد.")
                : Loc.CurrentLangCode == "ar"
                    ? $"الإصدار الرئيسي للنظام {Target().MajorVersion} · {quote.Days} يومًا · ‏{quote.Cost:N0} ¥ مقدمًا"
                    : Loc.TrF("loc.dynamic.55", quote.Route.MajorVersion, quote.Days, quote.Cost);
            if (quote.Route is { } route)
                quoteLabel.Text += $" · {technology.Languages().FirstOrDefault(l => l.Id == route.DevelopmentLanguageId)?.Label ?? route.DevelopmentLanguageId} v{route.DevelopmentLanguageMajor}";
            if (quote.Days > 0 && licensed && !affordable)
                quoteLabel.Text += "\n" + SoftwareText("资金不足。", "Insufficient funds.", "الرصيد غير كافٍ.");
        };
        int price = 0;
        Action refreshMajor = () => { };
        if (plan.Mode == SoftwareMode.Buyout)
        {
            string label = SoftwareText("大版本升级价（0 为免费）", "Major upgrade price (0 is free)", "سعر الترقية الرئيسية (صفر يعني مجانًا)");
            SoftwareNumber(page, label, label, 0, ProductPricing.Max, 0, value => { price = value; refreshMajor(); });
        }
        int threshold = SoftwareProductLine.MajorThreshold((SoftwareCategory)plan.Genre);
        var major = BusinessButton(page, "", "", () =>
        {
            if (TryPublishSoftwareMajor(release, price)) ShowSoftwareRelease(release);
        });
        var format = BusinessButton(page, "", "", () =>
        {
            string standard = GetSoftwareFormatStandard((SoftwareCategory)plan.Genre);
            if (TryUpdateReleasedSoftware(release, SoftwareUpdate.FormatCompatibility, new(FormatId: standard), SoftwareUpdateDays(SoftwareUpdate.Compatibility))) ShowSoftwareRelease(release);
        });
        format.Text = Loc.Tr("software.line.update.FormatCompatibility");
        double HardwareBenchmark() => line.SupportedSystems.SelectMany(system => RegionalMarket.Regions.Select(region =>
            ReadHardwareSystemMarket(system.SystemId, system.MajorVersion, region, GameMonth).MeanPerformance)).DefaultIfEmpty(0).Max();
        var hardware = BusinessButton(page, "", "", () =>
        {
            if (TryUpdateReleasedSoftware(release, SoftwareUpdate.HardwareOptimization, new(HardwareBaseline: HardwareBenchmark()),
                SoftwareUpdateDays(SoftwareUpdate.Compatibility))) ShowSoftwareRelease(release);
        });
        hardware.Text = Loc.Tr("software.line.update.HardwareOptimization");
        var operations = U04Operations(page, release);
        var majorInfo = BusinessLabel(page, "", "");
        var stop = BusinessButton(page, "", "", () =>
        {
            var confirm = new ConfirmationDialog { OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel"), DialogText = SoftwareText(
                "停止维护会降低口碑，加快用户流失，并在月结计入未到期合同的违约金。确认停止维护？",
                "Ending maintenance lowers reputation, accelerates user churn, and incurs penalties on unexpired contracts at month-end. End maintenance?",
                "يؤدي إيقاف الصيانة إلى تراجع السمعة وتسارع فقدان المستخدمين وفرض غرامات على العقود غير المنتهية عند إغلاق الشهر. هل تريد إيقاف الصيانة؟") };
            var risk = PreviewF09StopSoftwareMaintenance(release);
            if (!risk.CanApply) { confirm.Free(); return; }
            confirm.DialogText += $"\n{U04Text("riskseats")} {risk.AtRiskSeats:N0} · {U04Text("penalty")} ¥{risk.MaximumBreachCharge:N0}\n{U04Text("support")} + {U04Text("hosting")} · ¥{risk.EstimatedServiceCost:N0}";
            page.AddChild(confirm);
            confirm.Confirmed += () => { confirm.QueueFree(); if (TryStopSoftwareMaintenance(release, 3)) ShowSoftwareRelease(release); };
            confirm.Canceled += () => confirm.QueueFree();
            confirm.PopupCentered();
        });
        stop.Text = Loc.Tr("software.line.stop_maintenance");
        bool MaintenanceUnavailable() => SoftwareUpdateReserved(release) || line.Retired || IndustryServiceLifeSoftwareEnded(plan.DesktopId);
        refreshMajor = () =>
        {
            major.Text = $"{Loc.Tr("software.line.update.Major")} · {line.ContentUpdates}/{threshold}";
            var quote = PreviewSoftwareMajor(release, price);
            major.Disabled = quote.BlockReason != null;
            majorInfo.Text = quote.BlockReason ?? $"v{quote.Version} · {quote.Rating}/100 · {quote.PaidLicenses:N0} · {quote.UpgradeMonths} {Loc.Tr("ui.month_unit")}\n" +
                string.Join(" · ", quote.EstimatedFirstMonthOrders.Select(r => $"{DistributionRegionName(r.Key)} {r.Value:N0} × ¥{price}"));
        };
        return () =>
        {
            bool unavailable = MaintenanceUnavailable();
            refreshMajor();
            refreshPort();
            format.Disabled = unavailable || line.Reads(GetSoftwareFormatStandard((SoftwareCategory)plan.Genre));
            hardware.Disabled = unavailable || !SoftwareProductLine.HardwareOutdated(line, HardwareBenchmark());
            stop.Disabled = unavailable || !PreviewF09StopSoftwareMaintenance(release).CanApply;
            operations();
        };
    }
}
