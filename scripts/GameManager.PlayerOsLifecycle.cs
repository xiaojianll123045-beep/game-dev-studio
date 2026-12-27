using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string OsLifecycleText(string zh, string en, string ar) => Loc.IsRTL ? ar : Loc.UiText(zh, en);

    private string PlayerOsResearchWorkName(OsFollowUpProject work)
    {
        string name = OsProjects.FindProduct(work.ProductId)?.Name ?? work.ProductId;
        return work.Kind == OsWorkKind.MajorVersion ? $"{name} · {work.BaseMajorVersion + 1}.0" : name;
    }

    private double OsFirstReleaseEffort(OsProduct product, int year) => OsProjects.Projects.FirstOrDefault(project =>
        project.Id == product.Id && project.CompanyId == product.CompanyId && project.Status == OsProjectStatus.Published)?.RequiredPersonYears
        ?? OsProjectRules.CustomPersonYears(product.Architecture, OsProjectScale.Small, false, year, false, 1, false);


    private double PlayerOsFirstReleaseEffort(OsProduct product) => OsFirstReleaseEffort(product, CalendarYearAt(GameMonth));

    private double PlayerOsMajorEffort(OsProduct product) => FixF12OsRules.MajorEffort(PlayerOsFirstReleaseEffort(product));

    private (OsHardwareTarget Target, string Name)[] PlayerOsLaunchDevices() => Hardware.Products.Where(p => !p.Retired)
        .Select(p => (Target: OsTargetFromBlueprint(RivalHardwareId(p), p.Blueprint), p.Name))
        .Concat(MarketRivals.Firms.Where(IndependentRival).SelectMany(f => f.ShippedModels.Keys.Order()
            .Select(q => (OsTargetFromBlueprint(RivalMarketModelId(f.Name, q), RivalModelBlueprint(f, q)), f.Name))))
        .Where(device => device.Item1 != null).ToArray();

    public FixF12OsActionQuote PreviewPlayerOsMajor(string systemId, OsVersionFocus focus, string hardwareId = null, bool? breaksAbi = null)
    {
        if (!TryQuotePlayerOsMajor(systemId, focus, hardwareId, breaksAbi, out var product, out var current, out var proposal, out var id) ||
            !OsProjects.CanStartMajorVersion(ProductResearchCompany, product.Id, id, proposal, out double effort, PlayerOsLanguageSupportsIsa))
            return new("fix.f12.unavailable");
        return new(null, effort * proposal.CostPerPersonYear, effort);
    }

    internal bool TryStartPlayerOsMajor(string systemId, OsVersionFocus focus, string hardwareId = null) =>
        TryStartPlayerOsMajorWithAbi(systemId, focus, hardwareId);

    public bool TryStartPlayerOsMajorWithAbi(string systemId, OsVersionFocus focus, string hardwareId = null, bool? breaksAbi = null)
    {
        if (!TryQuotePlayerOsMajor(systemId, focus, hardwareId, breaksAbi, out var product, out var current, out var proposal, out var id) ||
            !OsProjects.TryStartMajorVersion(ProductResearchCompany, product.Id, id, proposal, PlayerOsLanguageSupportsIsa)) return false;
        current.Maintenance ??= OsProjectState.DefaultPlayerMaintenance(PlayerOsFirstReleaseEffort(product), proposal.CostPerPersonYear);
        return true;
    }

    private bool TryQuotePlayerOsMajor(string systemId, OsVersionFocus focus, string hardwareId, bool? breaksAbi,
        out OsProduct product, out OsVersion current, out OsVersionProposal proposal, out string id)
    {
        product = OsProjects.FindProduct(systemId);
        current = product?.LatestVersion;
        proposal = null;
        id = null;
        if (!CanStartPlayerProductResearch || !Enum.IsDefined(focus) || systemId == null) return false;
        if (product?.CompanyId != ProductResearchCompany || current == null) return false;
        OsHardwareTarget hardware = focus == OsVersionFocus.HardwareSupport
            ? current.Design == null ? PlayerOsLaunchDevices().FirstOrDefault(device => device.Target.Id == hardwareId).Target
                : FindPlayerOsHardwareTarget(hardwareId)
            : null;
        if (focus == OsVersionFocus.HardwareSupport ? hardware == null : hardwareId != null) return false;
        id = FormattableString.Invariant($"os-major/{product.Id}/{current.Major + 1}");
        proposal = CreateOsMajorProposal(product, focus, hardware, CalendarYearAt(GameMonth), PlayerResearchWage(), breaksAbi);
        return true;
    }

    private OsVersionProposal CreateOsMajorProposal(OsProduct product, OsVersionFocus focus, OsHardwareTarget hardware, int year,
        decimal wage, bool? breaksAbi = null)
    {
        var quality = product.LatestVersion.Quality;
        double Raise(double value) => FixF12OsRules.Score(value + FixF12OsRules.Balance.MajorQualityGain);
        quality = focus switch
        {
            OsVersionFocus.Performance => quality with { Performance = Raise(quality.Performance) },
            OsVersionFocus.Features => quality with { Usability = Raise(quality.Usability) },
            OsVersionFocus.HardwareSupport => quality with { Compatibility = Raise(quality.Compatibility) },
            OsVersionFocus.BugFixes => quality with { Stability = Raise(quality.Stability), Security = Raise(quality.Security) },
            _ => quality
        };
        double effort = FixF12OsRules.MajorEffort(OsFirstReleaseEffort(product, year));
        return new(focus, effort, OsProjectRules.CostPerPersonYear((double)wage), quality, hardware, breaksAbi);
    }

    public bool TrySchedulePlayerOsSupportEnd(string systemId, int major, int? dueMonth) =>
        PreviewPlayerOsSupportEnd(systemId, major, dueMonth).Available &&
        OsProjects.ScheduleSupportEnd(ProductResearchCompany, systemId, major, GameMonth, dueMonth);

    private void BuildPlayerOsLifecycle(Container parent, Action<Action> act, (OsHardwareTarget Target, string Name)[] devices)
    {
        var products = OsProjects.Products.Where(product => product.CompanyId == ProductResearchCompany).ToArray();
        if (products.Length == 0) return;
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, OsLifecycleText("操作系统版本与支持", "Operating system versions and support", "إصدارات أنظمة التشغيل ودعمها"),
            OsLifecycleText("为新版本分配内核研发人员；旧版停止支持后不再维护，软件可达量逐月下降。",
                "Assign kernel staff to new versions. After support ends, maintenance stops and software reach falls each month.",
                "خصّص مطوّري نواة للإصدارات الجديدة. بعد انتهاء الدعم تتوقف الصيانة ويتراجع وصول البرمجيات شهريًا."));
        string DateLabel(int month) => $"{CalendarYearAt(month):0000}-{month % 12 + 1:00}";
        foreach (var product in products)
        {
            var current = product.LatestVersion;
            card.AddChild(WorkspaceUi.Text(product.Name));
            foreach (var version in product.Versions)
            {
                string status = version.SupportEndedMonth is int ended
                    ? (Loc.IsRTL ? $"انتهى الدعم ({DateLabel(ended)})" : Loc.TrF("loc.dynamic.16", DateLabel(ended)))
                    : version.ScheduledSupportEndMonth is int due
                        ? (Loc.IsRTL ? $"ينتهي الدعم وفق الجدول ({DateLabel(due)})" : Loc.TrF("loc.dynamic.17", DateLabel(due)))
                        : OsLifecycleText("仍在支持", "Supported", "مدعوم");
                var row = WorkspaceUi.Actions();
                card.AddChild(WorkspaceUi.Text($"{version.Number} · {status}"));
                card.AddChild(row);
                U05Version(card, act, product, version);
                if (version.SupportEndedMonth.HasValue) continue;
                string period = OsLifecycleText("距停服月结的月数", "Months until support ends", "عدد الأشهر حتى انتهاء الدعم");
                var delay = new SpinBox { MinValue = 1, MaxValue = 120, Step = 1,
                    Value = Math.Clamp((version.ScheduledSupportEndMonth ?? GameMonth + 1) - GameMonth, 1, 120),
                    AccessibilityName = period, TooltipText = period };
                row.AddChild(delay);
                var schedule = WorkspaceUi.ActionButton("", () => act(() =>
                    TrySchedulePlayerOsSupportEnd(product.Id, version.Major, GameMonth + (int)delay.Value)));
                void SetDate() {
                    string date = DateLabel(GameMonth + (int)delay.Value);
                    var quote = PreviewPlayerOsSupportEnd(product.Id, version.Major, GameMonth + (int)delay.Value);
                    schedule.Disabled = !quote.Available;
                    schedule.TooltipText = quote.DisabledReason;
                    schedule.Text = Loc.IsRTL ? $"تحديد انتهاء الدعم: {date}" : Loc.TrF("loc.dynamic.18", date);
                }
                delay.ValueChanged += _ => SetDate();
                SetDate();
                schedule.Name = "U05Schedule";
                row.AddChild(schedule);
                if (version.ScheduledSupportEndMonth.HasValue)
                {
                    var cancel = WorkspaceUi.ActionButton(OsLifecycleText("撤销计划", "Cancel schedule", "إلغاء الجدولة"),
                        () => act(() => TrySchedulePlayerOsSupportEnd(product.Id, version.Major, null)));
                    cancel.Disabled = !PreviewPlayerOsSupportEnd(product.Id, version.Major, null).Available;
                    row.AddChild(cancel);
                }
            }

            var pending = OsProjects.FollowUps.FirstOrDefault(work => work.ProductId == product.Id && work.Kind == OsWorkKind.MajorVersion);
            string years = OsLifecycleText("人年", "person-years", "سنة عمل");
            if (pending != null)
            {
                card.AddChild(WorkspaceUi.Text($"{PlayerOsResearchWorkName(pending)} · {pending.CompletedPersonYears:0.00} / {pending.RequiredPersonYears:0.00} {years}"));
                continue;
            }
            var launch = WorkspaceUi.Actions();
            card.AddChild(launch);
            var focus = new OptionButton { AccessibilityName = OsLifecycleText("版本重点", "Version focus", "محور الإصدار") };
            foreach (string label in new[] {
                OsLifecycleText("性能", "Performance", "الأداء"), OsLifecycleText("新功能", "New features", "ميزات جديدة"),
                OsLifecycleText("新硬件支持", "New hardware support", "دعم أجهزة جديدة"), OsLifecycleText("修复缺陷", "Bug fixes", "إصلاح العيوب") }) focus.AddItem(label);
            focus.Select(0);
            launch.AddChild(focus);
            var newDevices = Array.Empty<(OsHardwareTarget Target, string Name)>();
            int loadedAbi = -1;
            var hardware = new OptionButton { AccessibilityName = OsLifecycleText("新增硬件", "New target hardware", "الأجهزة المستهدفة الجديدة") };
            launch.AddChild(hardware);
            var abi = U05Picker(launch, new[] { U05Text("auto"), "ABI ✓", "ABI ✗" }, "ABI");
            bool? BreakAbi() => abi.Selected switch { 1 => false, 2 => true, _ => null };
            var start = WorkspaceUi.ActionButton(
                Loc.IsRTL ? $"بدء تطوير {current.Major + 1}.0" : Loc.TrF("loc.dynamic.19", current.Major + 1),
                () => act(() => TryStartPlayerOsMajorWithAbi(product.Id, (OsVersionFocus)focus.Selected,
                    focus.Selected == (int)OsVersionFocus.HardwareSupport && hardware.Selected >= 0 ? newDevices[hardware.Selected].Target.Id : null, BreakAbi())));
            launch.AddChild(start);
            var estimate = WorkspaceUi.Text($"{PlayerOsMajorEffort(product):0.00} {years}");
            card.AddChild(estimate);
            void RefreshFocus() {
                using var preview = BeginGameWizardPreview();
                hardware.Visible = focus.Selected == (int)OsVersionFocus.HardwareSupport;
                if (hardware.Visible && loadedAbi != abi.Selected)
                {
                    string previous = hardware.Selected >= 0 ? newDevices[hardware.Selected].Target.Id : null;
                    hardware.Clear();
                    loadedAbi = abi.Selected;
                    newDevices = current.Design == null
                        ? devices.Where(d => !product.SupportsHardware(d.Target.Id)).ToArray()
                        : PlayerOsHardwareTargets().DistinctBy(t => t.Id)
                            .Where(t => !product.SupportsHardware(t.Id) && current.Design.SupportsHardware(t) &&
                                PreviewPlayerOsMajor(product.Id, OsVersionFocus.HardwareSupport, t.Id, BreakAbi()).Available)
                            .Select(t => (Target: t, Name: devices.FirstOrDefault(d => d.Target.Id == t.Id).Name ?? t.CpuFamily)).ToArray();
                    foreach (var device in newDevices)
                    {
                        hardware.AddItem($"{device.Name} · {device.Target.Id}");
                        if (device.Target.Id == previous) hardware.Select(hardware.ItemCount - 1);
                    }
                }
                if (hardware.Visible && newDevices.Length == 0)
                {
                    start.Disabled = true;
                    estimate.Text = OsLifecycleText("当前没有可新增的兼容型号。", "No compatible new models available.", "لا توجد طرازات جديدة متوافقة حالياً.");
                    return;
                }
                var quote = PreviewPlayerOsMajor(product.Id, (OsVersionFocus)focus.Selected,
                    hardware.Visible && hardware.Selected >= 0 ? newDevices[hardware.Selected].Target.Id : null, BreakAbi());
                bool breaks = BreakAbi() ?? focus.Selected == (int)OsVersionFocus.Features;
                estimate.Text = U05Quote(quote).Item2 + (breaks ? $" · ABI ✗ · {Loc.Tr("development.project.kind_software")} × {PreviewOsAbiApplications(product.Id, current.Major)}" : "");
                start.Disabled = !quote.Available;
            }
            abi.ItemSelected += _ => RefreshFocus();
            focus.ItemSelected += _ => RefreshFocus();
            hardware.ItemSelected += _ => RefreshFocus();
            RefreshFocus();
        }
    }
}
