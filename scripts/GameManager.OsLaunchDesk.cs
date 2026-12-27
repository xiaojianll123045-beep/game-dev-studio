using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void BuildOsLaunchDesk(Container card, Action<Action> act, (OsHardwareTarget Target, string Name)[] devices)
    {
        static string T(string zh, string en) => Loc.UiText(zh, en);
        HFlowContainer Row(Container parent)
        {
            var row = WorkspaceUi.Actions();
            parent.AddChild(row);
            return row;
        }
        OptionButton Choice(Container parent, string title, params string[] labels)
        {
            var pair = new VBoxContainer();
            parent.AddChild(pair);
            pair.AddChild(WorkspaceUi.Text(title));
            var box = new OptionButton { AccessibilityName = title };
            foreach (string label in labels) box.AddItem(label);
            pair.AddChild(box);
            return box;
        }
        WorkspaceUi.Heading(card, T("操作系统研发", "Operating system development"));
        bool researchBusy = Engineering.ResearchDue >= 0;
        bool hasOsCandidates = researchBusy || PortfolioOsCandidates().Any();
        bool noArch2 = QualifiedHardwareGeneration < 2 || !EngineeringDevices().Any(d => !d.Archived && d.Board != null &&
            d.Board.Architecture >= 2 && OsHardwareReady(d.Board));
        if (!hasOsCandidates || noArch2)
        {
            var notice = WorkspaceUi.Card(card, WorkspaceUi.Soft, WorkspaceUi.Warn);
            notice.Name = "OsLaunchHardwareNotice";
            if (!hasOsCandidates)
            {
                WorkspaceUi.Heading(notice, OsText("noCandidateTitle"));
                notice.AddChild(WorkspaceUi.Text(OsText(noArch2 ? "hardwarePrereq" : "noCandidateOnly"), 13, WorkspaceUi.Warn));
            }
            else notice.AddChild(WorkspaceUi.Text(OsText("certUnavailable"), 13, WorkspaceUi.Warn));
        }
        var namedSystems = TechHistoryCatalog.Current.Systems.Where(entry =>
            !TechAvailability.IsSystemAvailable(entry.Id) && FindOsHistory(entry.Id) != null &&
            (HistoricalOsReferenceTarget(entry.Id) != null || devices.Any(device =>
                MatchesRivalHistoricalTarget(entry, device.Target, HistoricalOsArchitecture(entry)) &&
                FixF12OsRules.HardwareShortfall(HistoricalOsArchitecture(entry), false, device.Target) == 0)))
            .OrderBy(entry => Loc.Tr(entry.NameKey), StringComparer.CurrentCulture).ToArray();
        var designs = Choice(Row(card), T("系统设计", "System design"), T("原创系统", "Original operating system"));
        foreach (var entry in namedSystems) designs.AddItem(Loc.Tr(entry.NameKey));
        var historical = Choice(Row(card), T("首发硬件", "Launch hardware"));
        var custom = new VBoxContainer();
        card.AddChild(custom);
        var name = new LineEdit { PlaceholderText = T("操作系统名称", "Operating system name"), MaxLength = 60 };
        custom.AddChild(name);
        var specs = Row(custom);
        string none = T("无", "None");
        var kernel = Choice(specs, T("内核", "Kernel"), T("监控程序", "Monitor"), T("宏内核", "Monolithic"), T("微内核", "Microkernel"), T("混合内核", "Hybrid"));
        var scheduler = Choice(specs, T("调度", "Scheduling"), T("单任务", "Single task"), T("协作式", "Cooperative"), T("抢占式", "Preemptive"), T("分时", "Time-sharing"));
        var users = Choice(specs, T("用户", "Users"), T("单用户", "Single user"), T("多用户", "Multi-user"));
        var memory = Choice(specs, T("内存", "Memory"), T("平坦", "Flat"), T("保护模式", "Protected"), T("虚拟内存", "Virtual"));
        var face = Choice(specs, T("界面", "Interface"), none, T("命令行", "Command line"), T("图形", "Graphical"));
        var api = Choice(specs, T("系统接口", "System API"), none, T("原生", "Native"), "POSIX");
        var security = Choice(specs, T("安全", "Security"), none, T("权限", "Permissions"), T("隔离", "Isolation"));
        var scale = Choice(specs, T("规模", "Scale"), T("小型", "Small"), T("中型", "Medium"), T("大型", "Large"));
        var license = Choice(specs, HardwarePreloadText("首发授权策略", "Launch license policy", "سياسة الترخيص عند الإطلاق"),
            HardwarePreloadText("零售", "Retail", "البيع بالتجزئة"), HardwarePreloadText("自家硬件预装", "First-party preload", "التثبيت المسبق على أجهزة الشركة"));
        OsSystemDesign Design() => new((OsKernel)kernel.Selected, (OsScheduler)scheduler.Selected,
            (OsUserModel)users.Selected, (OsMemoryModel)memory.Selected, (OsInterface)face.Selected,
            (OsSystemApi)api.Selected, (OsSecurityModel)security.Selected);

        var titles = devices.DistinctBy(d => d.Target.Id).ToDictionary(d => d.Target.Id, d => d.Name);
        string Model(OsHardwareTarget d) => titles.TryGetValue(d.Id, out var label) ? $"{label} · {d.Id}" : d.Id;
        string Details(OsHardwareTarget d) => $"{d.CpuFamily} · {d.AddressBits}-bit · RAM {d.RamBytes:N0} B · MMU {(d.HasMmu ? "✓" : "—")}";
        var models = PlayerOsHardwareTargets().Where(d => !string.IsNullOrWhiteSpace(d.CpuFamily)).DistinctBy(d => d.Id).ToArray();
        var market = TechMarket.Capture(this);
        var units = models.Select(d => d.CpuFamily).Distinct().ToDictionary(id => id, id => market.IsaUnits(id));
        var isas = units.Keys.OrderByDescending(id => units[id]).ThenBy(id => id, StringComparer.Ordinal).ToArray();
        string IsaLabel(string id) => $"{id} · {T("活跃设备", "Active devices")} {units[id]:N0}";
        var hardware = Row(custom);
        var isa = Choice(hardware, T("CPU 指令集", "CPU instruction set"), isas.Select(IsaLabel).ToArray());
        var model = Choice(hardware, T("首发型号与驱动", "Launch models and drivers"));
        var details = WorkspaceUi.Text("");
        custom.AddChild(details);
        var selected = new List<OsHardwareTarget>();
        var candidates = Array.Empty<OsHardwareTarget>();
        var historyTargets = Array.Empty<OsHardwareTarget>();
        var buttons = Row(custom);
        var picked = Choice(buttons, T("已选型号", "Selected models"));
        var languages = TechAvailability.AvailableLanguageIds.Distinct().OrderBy(LanguageResearchName).ToArray();
        var primary = Choice(Row(custom), T("首选语言", "Primary language"));
        custom.AddChild(WorkspaceUi.Text(T("预备语言（多选）· 首选语言无法覆盖的指令集将自动分配。",
            "Reserve languages (select multiple) · Used automatically for instruction sets the primary language cannot cover.")));
        var backups = Row(custom);
        var checks = new Dictionary<string, CheckBox>();
        var eligible = Array.Empty<string>();
        string Primary() => primary.Selected < 0 ? null : eligible[primary.Selected];
        string[] Reserves() => eligible.Where(id => id != Primary() && checks[id].ButtonPressed).ToArray();
        var coverage = WorkspaceUi.Text("");
        custom.AddChild(coverage);
        var estimate = WorkspaceUi.Text("");
        card.AddChild(estimate);
        string launchId = "CUSTOM_OS_" + Guid.NewGuid().ToString("N").ToUpperInvariant();

        OsProjectProposal Proposal()
        {
            var history = designs.Selected > 0 ? namedSystems[designs.Selected - 1] : null;
            var device = history == null ? selected.First() : historyTargets[historical.Selected];
            var terms = history != null ? FixF12RivalOsPrices.LaunchLicense(RivalHistoricalOsLicensePolicy(history), device.Kind) :
                license.Selected == 1 ? new OsLicenseTerms(OsLicensePolicy.FirstPartyPreinstall) :
                new OsLicenseTerms(OsLicensePolicy.Retail, FixF12OsRules.Balance.LaunchRetailFee);
            return new OsProjectProposal
            {
                Id = history?.Id ?? launchId, HistoricalId = history?.Id,
                Name = history == null ? name.Text.Trim() : Loc.Tr(history.NameKey),
                TargetHardware = device, AdditionalTargets = history == null ? selected.Skip(1).ToArray() : [],
                Design = history == null ? Design() : null,
                Architecture = history == null ? Design().LegacyArchitecture : HistoricalOsArchitecture(history),
                GraphicalInterface = history == null && face.Selected == (int)OsInterface.Graphical,
                Scale = history == null ? (OsProjectScale)scale.Selected : OsProjectScale.Small,
                PrimaryLanguageId = history == null ? Primary() : null,
                ReserveLanguageIds = history == null ? Reserves() : [],
                CostPerPersonYear = OsProjectRules.CostPerPersonYear((double)PlayerResearchWage()),
                Quality = new(50, 50, 50, 50, 50), License = terms };
        }

        FixF12OsActionQuote displayed = null;
        Dictionary<string, string> displayedLanguages = null;
        Button approve = null;
        approve = WorkspaceUi.ActionButton(T("批准预算并立项", "Approve estimate and start project"), () =>
        {
            if (displayed == null) return;
            var proposal = Proposal();
            var check = PreviewPlayerOsLaunch(proposal, out var fresh);
            if (!check.Available || check != displayed || displayedLanguages?.Count != fresh.IsaLanguages?.Count ||
                displayedLanguages?.Any(pair => fresh.IsaLanguages.GetValueOrDefault(pair.Key) != pair.Value) == true)
            {
                Refresh();
                estimate.Text += "\n" + T("报价或语言分配已更新，请重新确认。", "Estimate or language assignment changed. Review before approving.");
                return;
            }
            act(() => TryStartPlayerSystem(proposal, out _));
        }, primary: true);
        card.AddChild(approve);
        string[] Targets() => selected.Select(d => d.CpuFamily).Distinct().ToArray();
        void Refresh()
        {
            approve.Disabled = true;
            displayed = null;
            if (designs.Selected == 0)
            {
                foreach (var (id, box) in checks) box.Visible = id != Primary() && eligible.Contains(id);
                var targets = Targets();
                var map = TechCoverage.Assign(Primary(), Reserves(), targets, PlayerOsLanguageSupportsIsa, id => units[id]);
                coverage.Text = string.Join("\n", targets.Select(id => IsaLabel(id) + " → " +
                    (map.TryGetValue(id, out var language) ? LanguageResearchName(language) : T("未覆盖", "Uncovered"))));
                var incompatible = selected.FirstOrDefault(d => !Design().SupportsHardware(d));
                estimate.Text = selected.Count == 0 ? T("请添加首发型号。", "Add a launch model.") :
                    !Design().Valid ? T("请检查组合。监控程序只支持单任务或协作式调度，多用户需要权限，隔离需要内存保护，POSIX 需要多任务和非监控内核。",
                        "A monitor needs single-task or cooperative scheduling. Multi-user needs permissions, isolation needs protected memory, and POSIX needs multitasking and a non-monitor kernel.") :
                    incompatible != null ? Model(incompatible) + " · " + T("请检查位宽、内存和 MMU。", "Check address width, RAM and MMU.") :
                    map.Count != targets.Length ? T("请选择预备语言或研发缺失的 ISA 后端。", "Select reserve languages or develop the missing ISA backends.") :
                    string.IsNullOrWhiteSpace(name.Text) ? name.PlaceholderText : "";
                if (estimate.Text.Length > 0) return;
            }
            else if (historical.Selected < 0) { estimate.Text = Loc.Tr("fix.f12.unavailable"); return; }
            var proposal = Proposal();
            var quote = PreviewPlayerOsLaunch(proposal, out var projection);
            estimate.Text = U05Quote(quote).Item2;
            if (!quote.Available) return;
            displayed = quote;
            displayedLanguages = projection.IsaLanguages;
            if (proposal.HistoricalId == null && displayedLanguages != null)
                coverage.Text = string.Join("\n", Targets().Select(id => IsaLabel(id) + " → " + LanguageResearchName(displayedLanguages[id])));
            approve.Disabled = false;
            if (proposal.HistoricalId == null && projection.Effort is { } effort)
                estimate.Text += $"\n{T("工作量（人年）", "Effort (person-years)")} · {T("核心", "Core")} {effort.Core:0.###} · " +
                    $"{T("移植", "Ports")} {effort.Ports:0.###} · {T("驱动", "Drivers")} {effort.Drivers:0.###} · {T("验证", "Validation")} {effort.Validation:0.###}";
            var device = proposal.HistoricalId == null && picked.Selected >= 0 ? selected[picked.Selected] : proposal.TargetHardware;
            if (PreviewOsDeviceQuality(projection, device.Id) is { } q)
                estimate.Text += $"\n{Model(device)} · {Details(device)}\n" +
                    $"{Loc.Tr("dev.program_stable")} {q.Stability:N0} · {Loc.Tr("devmenu.pos_performance")} {q.Performance:N0} · UX {q.Usability:N0} · ABI {q.Compatibility:N0} · {Loc.Tr("insurance.offer.security")} {q.Security:N0}";
        }

        foreach (string id in languages)
        {
            var check = new CheckBox { Text = LanguageResearchName(id) };
            backups.AddChild(check);
            checks.Add(id, check);
            check.Toggled += _ => Refresh();
        }
        Button add = null, remove = null;
        add = WorkspaceUi.ActionButton(T("添加型号", "Add model"), () =>
        {
            if (model.Selected < 0) return;
            var target = candidates[model.Selected];
            if (!selected.Contains(target)) selected.Add(target);
            UpdateTargets();
        });
        hardware.AddChild(add);
        remove = WorkspaceUi.ActionButton(T("移除型号", "Remove model"), () =>
        {
            if (picked.Selected < 0) return;
            selected.RemoveAt(picked.Selected);
            UpdateTargets();
        });
        buttons.AddChild(remove);
        void ShowModel()
        {
            var candidate = model.Selected < 0 ? null : candidates[model.Selected];
            details.Text = candidate == null ? T("没有可用的首发硬件。", "No launch hardware available.") : Details(candidate);
            add.Disabled = candidate == null || selected.Contains(candidate);
            remove.Disabled = selected.Count == 0;
        }
        void FilterModels()
        {
            model.Clear();
            candidates = isa.Selected < 0 ? [] : models.Where(d => d.CpuFamily == isas[isa.Selected]).ToArray();
            foreach (var d in candidates) model.AddItem(Model(d));
            ShowModel();
        }
        void UpdateTargets()
        {
            picked.Clear();
            foreach (var d in selected) picked.AddItem(Model(d));
            if (selected.Count > 0) picked.Select(selected.Count - 1);
            ShowModel();
            string previous = Primary();
            primary.Clear();
            var targets = Targets();
            eligible = languages.Where(id => targets.Any(cpu => PlayerOsLanguageSupportsIsa(id, cpu))).ToArray();
            foreach (string id in eligible)
            {
                string list = string.Join(", ", targets.Where(cpu => PlayerOsLanguageSupportsIsa(id, cpu)));
                primary.AddItem(LanguageResearchName(id));
                primary.SetItemTooltip(primary.ItemCount - 1, list);
                checks[id].TooltipText = list;
            }
            int index = Array.IndexOf(eligible, previous);
            if (index >= 0) primary.Select(index);
            Refresh();
        }
        void SwitchDesign()
        {
            custom.Visible = designs.Selected == 0;
            historical.GetParent<Control>().Visible = !custom.Visible;
            historical.Clear();
            if (!custom.Visible)
            {
                var history = namedSystems[designs.Selected - 1];
                var architecture = HistoricalOsArchitecture(history);
                var matching = devices.Select(d => d.Target).Where(d => MatchesRivalHistoricalTarget(history, d, architecture) &&
                    FixF12OsRules.HardwareShortfall(architecture, false, d) == 0);
                if (HistoricalOsReferenceTarget(history.Id) is { } reference) matching = matching.Prepend(reference);
                historyTargets = matching.DistinctBy(d => d.Id).ToArray();
                foreach (var target in historyTargets) historical.AddItem(Model(target));
            }
            Refresh();
        }
        designs.ItemSelected += _ => SwitchDesign();
        isa.ItemSelected += _ => FilterModels();
        model.ItemSelected += _ => ShowModel();
        name.TextChanged += _ => Refresh();
        foreach (var choice in new[] { historical, kernel, scheduler, users, memory, face, api, security, scale, license, primary, picked })
            choice.ItemSelected += _ => Refresh();
        FilterModels();
        if (candidates.Length > 0) selected.Add(candidates[0]);
        UpdateTargets();
        SwitchDesign();
    }
}
