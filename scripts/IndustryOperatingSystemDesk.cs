using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal void BuildIndustryOperatingSystem(VBoxContainer body)
    {
        if (!HasIndustryCampaign) return;
        // Keep the stage guide outside the detail scroll so its primary action never scrolls away.
        var stageHost = WorkspaceUi.Stack(); body.AddChild(stageHost);
        var detail = new ScrollContainer { Name = "OsDetailScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 20) };
        body.AddChild(detail);
        var panel = WorkspaceUi.Stack(); detail.AddChild(panel);
        VBoxContainer launch = null;
        var viewportSize = body.GetViewportRect().Size;
        bool compact = viewportSize.Y < 620 || viewportSize.X < 900;
        void FitStageViewport()
        {
            if (!GodotObject.IsInstanceValid(detail) || !detail.IsInsideTree() || !GodotObject.IsInstanceValid(body)) return;
            ScrollContainer outer = null;
            for (Node node = body.GetParent(); node != null; node = node.GetParent())
                if (node is ScrollContainer sc) { outer = sc; break; }
            if (outer == null) return;
            var size = body.GetViewportRect().Size;
            bool narrow = size.Y < 620 || size.X < 900;
            foreach (Node child in body.GetChildren())
                if (child != stageHost && child != detail && child is Control sectionHeading) sectionHeading.Visible = !narrow;
            if (stageHost.FindChild("OsStageProgressBar", true, false) is Control progressBar) progressBar.Visible = !narrow;
            float reserved = 0;
            int gaps = 0;
            foreach (Node child in body.GetChildren())
            {
                if (child == detail || child is not Control control || !control.Visible) continue;
                reserved += control.GetCombinedMinimumSize().Y;
                gaps++;
            }
            float room = outer.Size.Y - reserved - body.GetThemeConstant("separation") * gaps;
            float wanted = Math.Max(20, room - 2);
            if (Math.Abs(detail.CustomMinimumSize.Y - wanted) > .5f) detail.CustomMinimumSize = new Vector2(0, wanted);
        }
        var fit = new Timer { Name = "OsStageViewportTimer", WaitTime = .1, Autostart = true };
        body.AddChild(fit);
        fit.Timeout += FitStageViewport;
        int page = 0;
        var pageScroll = new int[2];
        bool stageExpanded = false;
        int scrollRequest = 0;
        void RestorePageScroll(int target)
        {
            int request = ++scrollRequest;
            detail.ScrollVertical = 0;
            if (target <= 0) return;
            detail.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, target);
            var settle = new Timer { Name = "OsPageScrollSettle", WaitTime = .05, OneShot = true, Autostart = true };
            detail.AddChild(settle);
            settle.Timeout += () =>
            {
                if (request == scrollRequest && GodotObject.IsInstanceValid(detail)) detail.ScrollVertical = target;
                if (GodotObject.IsInstanceValid(settle)) settle.QueueFree();
            };
        }
        void SwitchPage(int next, bool top = false)
        {
            if (next == page)
            {
                if (top) detail.ScrollVertical = 0;
                return;
            }
            pageScroll[page] = detail.ScrollVertical;
            page = next;
            Draw();
            RestorePageScroll(top ? 0 : pageScroll[page]);
        }
        void ToggleStageDetails()
        {
            int keep = detail.ScrollVertical;
            stageExpanded = !stageExpanded;
            Draw();
            RestorePageScroll(keep);
        }
        string workloadId = "";
        void Draw() {
            WorkspaceUi.Clear(stageHost);
            WorkspaceUi.Clear(panel);
            var state = OsProduct;
            var e = Engineering;
            var rules = OsBalance.Value;
            var devices = EngineeringDevices().Where(t => !t.Archived).ToArray();
            var target = devices.FirstOrDefault(t => t.Id == state.Target) ?? devices.FirstOrDefault();
            var board = target?.Board;
            bool noOsCandidates = e.ResearchDue < 0 && !PortfolioOsCandidates().Any();
            bool noArch2 = QualifiedHardwareGeneration < 2 || !devices.Any(d => !d.Archived && d.Board != null &&
                d.Board.Architecture >= 2 && OsHardwareReady(d.Board));
            var releaseNow = state.Release;
            var certTargets = releaseNow == null || releaseNow.Distribution == IndustryOsDistribution.Embedded
                ? Array.Empty<HardwareEngineeringTarget>()
                : devices.Where(d => !d.Own && IndustryOperatingSystemState.ProfileFits(releaseNow.Kernel, releaseNow.Plugins, releaseNow.Plugins, d.Board)).ToArray();
            bool certAvailable = releaseNow != null && releaseNow.Distribution != IndustryOsDistribution.Embedded &&
                releaseNow.DriverGeneration == state.DriverGeneration && certTargets.Length > 0;
            DrawOsProjectStage(stageHost, state, e, rules, devices, target, board, noOsCandidates, noArch2, compact, page,
                stageExpanded, ToggleStageDetails, next => SwitchPage(next), () => SwitchPage(0, true), () => SwitchPage(1, true));
            FitStageViewport();
            void Button(Container parent, string title, bool enabled, Action action, string tooltip = "") {
                var button = WorkspaceUi.ActionButton(title, () => { action(); Draw(); });
                button.Disabled = !enabled; button.TooltipText = tooltip; parent.AddChild(button);
            }
            void DrawDesktopBrand(VBoxContainer launch)
            {
                if (state.Release?.Gui != true && !state.UseDesktopBrand) return;
                launch.AddChild(WorkspaceUi.Text(OsText("desktopBrandLabel")));
                var name = new LineEdit { Name = "StudioOsBrandName", MaxLength = 32,
                    Text = state.DesktopBrand.Length > 0 ? state.DesktopBrand : SuggestedStudioOsBrand };
                launch.AddChild(name);
                var apply = WorkspaceUi.ActionButton(OsText("desktopUse"), () => {
                    string brand = name.Text.Trim();
                    if (brand.Length is 0 or > 32 || brand.Any(char.IsControl) || state.Release?.Gui != true) return;
                    state.DesktopBrand = brand;
                    state.UseDesktopBrand = true;
                    Draw();
                });
                apply.Name = "ActivateStudioOsBrand";
                launch.AddChild(apply);
                void CheckName(string input) => apply.Disabled = state.Release?.Gui != true || string.IsNullOrWhiteSpace(input) ||
                    state.UseDesktopBrand && input.Trim() == state.DesktopBrand;
                name.TextChanged += CheckName;
                CheckName(name.Text);
                if (state.UseDesktopBrand) Button(launch, OsText("desktopStock"), true, () => state.UseDesktopBrand = false);
            }
            bool Ready(IndustryOsDistribution mode) => _res.Money >= rules.ReleaseCost && state.CanPublish(mode, board,
                e.Researched, IndustryTech.CompilerMaturity, PublishedCompilerAvailable, rules.CompilerMaturity);
            var available = Enum.GetValues<IndustryOsDistribution>().Where(Ready).ToArray();
            if (page == 0)
            {
            var lab = WorkspaceUi.Card(panel);
            WorkspaceUi.Heading(lab, OsText("lab"), compact ? null : OsText("labHelp"));
            var ownSystem = OsProjects.Products.FirstOrDefault(p => p.CompanyId == PlayerTechCompany && p.LatestVersion != null);
            if (ownSystem != null) U02Button(lab, U02Text("platform"), () => U02ShowDistribution(4, SystemSdkTarget(ownSystem.Id, ownSystem.LatestVersion.Major)));
            if (board == null) { lab.AddChild(WorkspaceUi.Text(OsText("noTarget"))); DrawDesktopBrand(lab); return; }
            var picker = new OptionButton { Name = "OsReferenceHardware" };
            foreach (var t in devices) picker.AddItem(t.Name);
            picker.Select(Array.IndexOf(devices, target)); lab.AddChild(picker);
            picker.ItemSelected += i => { state.Target = devices[(int)i].Id; Draw(); };
            lab.AddChild(WorkspaceUi.ActionButton(Loc.Tr("research_portfolio.heading"), () => ShowIndustryDesk("technology")));
            var kernels = WorkspaceUi.Actions(); lab.AddChild(kernels);
            foreach (var k in Enum.GetValues<HardwareEngineeringKernel>()) {
                Button(kernels, (k == state.Kernel ? "● " : "") + OsText("kernel." + k) + $" {HardwareEngineeringBalance.At("kernelFloor", (int)k):P0}",
                    k != state.Kernel && IndustryOperatingSystemState.ProfileFits(k, state.Plugins, e.Researched, board), () => state.Kernel = k, OsText("tip." + k));
            }
            foreach (var node in HardwareEngineeringBalance.Nodes.Value) {
                bool known = e.Researched.HasFlag(node.Flag), on = state.Plugins.HasFlag(node.Flag);
                string suffix = known ? (on ? " ☑" : " ☐") : e.ResearchId == node.Id ? OsText("due", e.ResearchDue) : $"   ¥{HardwareEngineeringBalance.Get("osResearchCost"):N0}";
                string requirement = OsText("requires", OsText("cap." + node.Cap), node.Prereq == "None" ? "—" : OsText("node." + node.Prereq));
                bool supported = HardwareEngineeringStack.HasCap(board, node.Cap);
                if (!known) lab.AddChild(WorkspaceUi.Text(OsText("node."+node.Id) +
                    (e.ResearchId==node.Id ? OsText("due",e.ResearchDue) : " · "+requirement)));
                else Button(lab, OsText("node." + node.Id) + suffix, on || supported && state.Plugins.HasFlag(node.Requires), () => {
                    state.Plugins = HardwareEngineeringStack.Supported(board, on ? state.Plugins & ~node.Flag : state.Plugins | node.Flag);
                    if (!state.Plugins.HasFlag(HardwareEngineeringPlugin.Hal)) state.GuiEnabled = false;
                    if (!IndustryOperatingSystemState.ProfileFits(state.Kernel, state.Plugins, e.Researched, board)) state.Kernel = HardwareEngineeringKernel.Monitor;
                }, OsText("tip." + node.Id) + "\n" + requirement);
            }
            Button(lab, state.GuiKit ? (state.GuiEnabled ? "☑ " : "☐ ") + OsText("gui") : OsText("buildGui", rules.GuiCost), state.Plugins.HasFlag(HardwareEngineeringPlugin.Hal) && (state.GuiKit || _res.Money >= rules.GuiCost), () => {
                if (state.GuiKit) state.GuiEnabled = !state.GuiEnabled;
                else if (OsPay(rules.GuiCost)) state.GuiKit = state.GuiEnabled = true;
            });
            var previewBoard = board with { Kernel = state.Kernel, Plugins = state.Plugins, AbiDepth = e.AbiDepth };
            var preview = HardwareEngineeringStack.Profile(previewBoard, HardwareEngineeringStack.Typical(board), target.Raw, HardwareLimits.ComputeFactor, port: true);
            var overhead = IndustryOsKernelOverhead(previewBoard, HardwareEngineeringStack.Supported(previewBoard, state.Plugins), HardwareEngineeringStack.MemoryMb(board));
            bool useKb = preview.AddressableMb < 1;
            string resources = OsText("resources", overhead.Cpu, overhead.Ram, preview.AddressableMb * (useKb ? 1024 : 1),
                IndustryTech.CompilerMaturity, e.AbiDepth, HardwareEngineeringMaintenanceLoad);
            if (useKb) resources = resources.Replace(" MB", " KB").Replace(" Mo", " Ko").Replace(" Мб", " Кб");
            var summary = WorkspaceUi.Card(panel);
            summary.Name = "OsPlanSummary";
            WorkspaceUi.Heading(summary, OsText("summary"), OsText("kernel." + state.Kernel) + " · " + OsText("abi." + e.Abi));
            summary.AddChild(WorkspaceUi.Text(resources));
            summary.AddChild(WorkspaceUi.Text(OsText("typical", preview.Fps, Loc.Tr("mod_risk." + preview.Crash),
                preview.PortMonths * HardwareEngineeringPortLabor / 12)));
            int compatible = devices.Count(device => state.ValidProfile(e.Researched, device.Board));
            summary.AddChild(WorkspaceUi.Text(OsText("fit", compatible, devices.Length, available.Length == 0 ? "—" :
                string.Join(" · ", available.Select(mode => OsText("model." + mode))))));
            summary.AddChild(WorkspaceUi.Text(OsText("tip.abi." + e.Abi), 13, WorkspaceUi.Muted));
            foreach (var policy in Enum.GetValues<HardwareEngineeringAbi>()) Button(lab, (e.Abi == policy ? "● " : "") + OsText("abi." + policy), e.Abi != policy, () => e.Abi = policy, OsText("tip.abi." + policy));
            }
            if (page == 1)
            {
            launch = WorkspaceUi.Card(panel); WorkspaceUi.Heading(launch, OsText("publish"), OsText("requirements", rules.CompilerMaturity, rules.ReleaseCost));
            if (noArch2)
            {
                var releaseHardwareNotice = WorkspaceUi.Text(OsText("certUnavailable"), 13, WorkspaceUi.Warn);
                releaseHardwareNotice.Name = "OsReleaseHardwareNotice";
                launch.AddChild(releaseHardwareNotice);
            }
            if (state.Release is {} released) launch.AddChild(WorkspaceUi.Text(OsText("version", released.Revision, OsText("model." + released.Distribution), released.DriverGeneration, state.DriverGeneration)));
            var modes = WorkspaceUi.Actions(); launch.AddChild(modes);
            foreach (var mode in Enum.GetValues<IndustryOsDistribution>()) Button(modes, OsText("model." + mode), available.Contains(mode),
                () => {
                    ObserveOperatingSystemContracts();
                    if (state.Publish(GameMonth, mode, board, e.Researched, IndustryTech.CompilerMaturity, PublishedCompilerAvailable, rules, OsPay))
                        PublishOpenCoreTechnology(state.Release);
                });
            if (state.Release is {} shipping) Button(launch, OsText("mount"), IndustryOperatingSystemState.ProfileFits(shipping.Kernel, shipping.Plugins, e.Researched, Hardware.Draft) &&
                (state.DraftImage != shipping || Hardware.Draft.Kernel != shipping.Kernel || Hardware.Draft.Plugins != shipping.Plugins), () => { Hardware.Draft.Kernel = shipping.Kernel; Hardware.Draft.Plugins = shipping.Plugins; state.DraftImage = shipping; });
            DrawDesktopBrand(launch);
            if (state.Release?.Distribution == IndustryOsDistribution.OpenCore) {
                var locks = WorkspaceUi.Actions(); launch.AddChild(locks);
                foreach (int pct in new[]{0,50,100}) Button(locks, OsText("bundle", pct), pct != state.BundlePercent && GameMonth >= state.ReviewUntil, () => { ObserveOperatingSystemContracts(); state.ConfigureBundle(GameMonth, pct); });
                launch.AddChild(WorkspaceUi.Text(OsText("fork", state.ForkRisk, Empire.Antitrust)));
                if (GameMonth < state.ReviewUntil) launch.AddChild(WorkspaceUi.Text(OsText("review", state.ReviewUntil)));
            }
            double cost = rules.CertificationCost + rules.SupportMonths * rules.SupportPerMonth;
            if (!certAvailable)
            {
                var certNotice = WorkspaceUi.Text(OsText("certUnavailableShort"), 13, WorkspaceUi.Warn);
                certNotice.Name = "OsCertificationUnavailableNotice";
                launch.AddChild(certNotice);
            }
            foreach (var oem in devices.Where(d => !d.Own)) {
                bool certified = state.Drivers.TryGetValue(oem.Id, out var d) && d.Generation == state.DriverGeneration && state.Release?.DriverGeneration == state.DriverGeneration;
                Button(launch, certified ? OsText("certified", oem.Name) : OsText("certify", oem.Name, cost), _res.Money >= cost && state.CanCertify(oem.Id, oem.Board),
                    () => state.Certify(GameMonth, oem.Id, oem.Players, oem.Board, rules, OsPay), OsText("certHelp", rules.SupportMonths));
            }
            if (state.Release is {} active) {
                var results = WorkspaceUi.Card(panel);
                results.Name = "OsReleaseResults";
                WorkspaceUi.Heading(results, OsText("results"), OsText("model." + active.Distribution));
                bool postReleaseStatement = state.Statement is {} settled && settled.Month > active.Month;
                if (!postReleaseStatement) results.AddChild(WorkspaceUi.Text(OsText("pendingPostRelease")));
                if (state.Statement is {} s && s.Month > active.Month) results.AddChild(WorkspaceUi.Text(OsText("statement", s.Month, s.Installs, s.Forked, s.Royalties, s.Services, state.LicensedBase, state.ServiceBase, state.ForkBase)));
                var oems = devices.Where(device => !device.Own).ToArray();
                int certifiedCount = oems.Count(device => active.DriverGeneration == state.DriverGeneration &&
                    state.Drivers.TryGetValue(device.Id, out var driver) && driver.Generation == state.DriverGeneration);
                results.AddChild(WorkspaceUi.Text(OsText("drivers", certifiedCount, oems.Length, HardwareEngineeringMaintenanceLoad)));
                if (!certAvailable)
                {
                    var resultsCertNotice = WorkspaceUi.Text(OsText("certUnavailableShort"), 13, WorkspaceUi.Warn);
                    resultsCertNotice.Name = "OsResultsCertificationNotice";
                    results.AddChild(resultsCertNotice);
                }
                if (active.DriverGeneration != state.DriverGeneration)
                    results.AddChild(WorkspaceUi.Text(OsText("renew"), 13, WorkspaceUi.Warn));
            }
            }
            if (page == 0)
            {
            var apps = WorkspaceUi.Card(panel); WorkspaceUi.Heading(apps, OsText("workloads"));
            var loads = _devMgr.Projects.Select(p => (id: "game/" + p.DesktopId, name: p.Name, game: p, work: (Func<HardwareEngineeringWorkload>)(() => IndustryOsWorkload(p)))).ToList();
            if (_software.Current is {} app) loads.Add(("app/" + app.DesktopId, app.Name, null, () => IndustryOsStudioWorkload(app)));
            foreach (var proto in EmpireRules.Value.Products) if (rules.Workloads.ContainsKey(proto.Id))
                loads.Add(("product/" + proto.Id, Loc.UiText(proto.Zh, proto.En), null, () => rules.Software(proto.Id)));
            if (loads.Count == 0) return;
            int index = Math.Max(0, loads.FindIndex(item => item.id == workloadId));
            var programs = new OptionButton { Name = "OsWorkload" }; apps.AddChild(programs);
            foreach (var item in loads) programs.AddItem(item.name);
            programs.Select(index);
            programs.ItemSelected += i => { workloadId = loads[(int)i].id; Draw(); };
            DrawHardwareEngineeringProfiler(apps, loads[index].work(), loads[index].game);
            }
        }
        Draw();
    }

    private enum OsStagePhase { Design, Research, Certification, Release, Maintenance }

    // Read-only stage derivation for the legacy OsProduct state. The guide never advances time,
    // charges a fee by itself, or writes a new saved field; every primary action calls an
    // existing operation or scrolls to the existing control.
    private void DrawOsProjectStage(VBoxContainer host, IndustryOperatingSystemState state, HardwareEngineeringState eng,
        IndustryOsRules rules, HardwareEngineeringTarget[] devices, HardwareEngineeringTarget target,
        IndustryHardwareBlueprint board, bool noOsCandidates, bool noArch2, bool compact, int page,
        bool expanded, Action toggleDetails, Action<int> switchPage, Action showDesign, Action showLaunch)
    {
        static string T(string zh, string en) => Loc.UiText(zh, en);
        var release = state.Release;
        bool researchActive = !string.IsNullOrWhiteSpace(eng.ResearchId);
        bool designProfile = state.ValidProfile(eng.Researched, board);
        var stageModes = Enum.GetValues<IndustryOsDistribution>().Where(mode => state.CanPublish(mode, board, eng.Researched,
            IndustryTech.CompilerMaturity, PublishedCompilerAvailable, rules.CompilerMaturity)).ToArray();
        // Embedded is a direct preload shortcut, not completion of the general-purpose design stage.
        // Only OEM or open-source readiness advances the guide from design/research to release.
        bool generalTechReady = stageModes.Any(mode => mode != IndustryOsDistribution.Embedded);
        var stageOems = release == null || release.Distribution == IndustryOsDistribution.Embedded
            ? Array.Empty<HardwareEngineeringTarget>()
            : devices.Where(device => !device.Own && IndustryOperatingSystemState.ProfileFits(release.Kernel, release.Plugins, release.Plugins, device.Board)).ToArray();
        int stageCertified = release == null ? 0 : stageOems.Count(device => release.DriverGeneration == state.DriverGeneration &&
            state.Drivers.TryGetValue(device.Id, out var driver) && driver.Generation == state.DriverGeneration);
        int stagePending = stageOems.Length - stageCertified;
        bool postReleaseStatement = release != null && state.Statement is {} settled && settled.Month > release.Month;
        bool certAvailable = release != null && release.Distribution != IndustryOsDistribution.Embedded &&
            release.DriverGeneration == state.DriverGeneration && stageOems.Length > 0;
        var phase = release == null
            ? (researchActive ? OsStagePhase.Research : generalTechReady ? OsStagePhase.Release : OsStagePhase.Design)
            : release.DriverGeneration != state.DriverGeneration ? OsStagePhase.Release
            : release.Distribution != IndustryOsDistribution.Embedded && stagePending > 0 ? OsStagePhase.Certification
            : !postReleaseStatement ? OsStagePhase.Release : OsStagePhase.Maintenance;
        string StageName(OsStagePhase value) => value switch {
            OsStagePhase.Design => T("设计", "Design"),
            OsStagePhase.Research => T("研发", "R&D"),
            OsStagePhase.Certification => T("认证", "Certify"),
            OsStagePhase.Release => T("发行", "Release"),
            _ => T("维护", "Maintain")
        };
        bool StageDone(OsStagePhase value) => value switch {
            OsStagePhase.Design => phase != OsStagePhase.Design && (designProfile || release != null),
            OsStagePhase.Research => phase != OsStagePhase.Research && (generalTechReady || release != null),
            OsStagePhase.Certification => phase != OsStagePhase.Certification && certAvailable && stagePending == 0,
            OsStagePhase.Release => phase != OsStagePhase.Release && release != null,
            _ => false
        };

        var card = WorkspaceUi.Card(host, WorkspaceUi.Soft, WorkspaceUi.Accent);
        card.Name = "OsProjectStageCard";
        card.AddThemeConstantOverride("separation", compact ? 3 : 5);
        if (card.GetParent() is Control surface) surface.Name = "OsProjectStagePanel";
        if (compact && card.GetParent() is PanelContainer compactSurface)
        {
            var compactStyle = UiTheme.Box("card", "Fieldnotes");
            compactStyle.SetCornerRadiusAll(UiTheme.Metric("radius_small"));
            compactStyle.ContentMarginTop = compactStyle.ContentMarginBottom = 4;
            compactStyle.ContentMarginLeft = compactStyle.ContentMarginRight = 8;
            compactStyle.BgColor = WorkspaceUi.Soft;
            compactStyle.BorderColor = WorkspaceUi.Accent;
            compactStyle.SetBorderWidthAll(0);
            compactStyle.BorderWidthLeft = UiTheme.Metric("gap_tight");
            compactSurface.AddThemeStyleboxOverride("panel", compactStyle);
        }
        var header = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        header.Name = "OsStageHeader";
        header.AddThemeConstantOverride("separation", 10);
        card.AddChild(header);
        var title = WorkspaceUi.Title(T("OS项目阶段", "OS project stages"), size: "section");
        title.Name = "OsStageTitle";
        title.AutowrapMode = TextServer.AutowrapMode.Off;
        if (compact) title.AddThemeFontSizeOverride("font_size", 16);
        header.AddChild(title);
        var pageTabs = new HBoxContainer { Name = "OsPageTabs", SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        pageTabs.AddThemeConstantOverride("separation", 4);
        header.AddChild(pageTabs);
        foreach (var (index, label, name) in new[] {
            (0, T("设计与研发", "Design"), "OsPage_Design"),
            (1, T("发行与维护", "Release"), "OsPage_Release") })
        {
            var tab = WorkspaceUi.ActionButton(label, () => switchPage(index), primary: index == page);
            tab.Name = name;
            tab.AccessibilityName = label;
            tab.SetMeta("os_page_active", index == page);
            pageTabs.AddChild(tab);
            tab.CustomMinimumSize = new Vector2(88, 34);
            tab.AutowrapMode = TextServer.AutowrapMode.Off;
        }
        var steps = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        steps.Name = "OsStageSteps";
        steps.AddThemeConstantOverride("separation", 10);
        if (compact) header.AddChild(steps); else card.AddChild(steps);
        foreach (var item in new[] { OsStagePhase.Design, OsStagePhase.Research, OsStagePhase.Certification, OsStagePhase.Release, OsStagePhase.Maintenance })
        {
            bool current = item == phase;
            bool done = !current && StageDone(item);
            var step = WorkspaceUi.Text((current ? "● " : done ? "✓ " : "○ ") + StageName(item), 13,
                current ? WorkspaceUi.Accent : done ? WorkspaceUi.Ink : WorkspaceUi.Muted);
            step.Name = "OsStage_" + item;
            step.AutowrapMode = TextServer.AutowrapMode.Off;
            steps.AddChild(step);
        }
        string progressText, completionText, blockerText, nextText, primaryText;
        string compactCurrentText = "";
        double? progressRatio = null;
        bool blocked = true;
        Action primaryAction = showLaunch;
        var nodes = HardwareEngineeringBalance.Nodes.Value;
        int knownCaps = nodes.Count(node => eng.Researched.HasFlag(node.Flag));
        double certCost = rules.CertificationCost + rules.SupportMonths * rules.SupportPerMonth;

        if (phase == OsStagePhase.Design)
        {
            int met = 0, total = 8;
            if (board != null) met++;
            if (designProfile) met++;
            if (state.GuiKit) met++;
            if (state.GuiEnabled) met++;
            if (state.Kernel != HardwareEngineeringKernel.Monitor) met++;
            if (state.Plugins.HasFlag(HardwareEngineeringPlugin.Preempt) && state.Plugins.HasFlag(HardwareEngineeringPlugin.Hal)) met++;
            if (PublishedCompilerAvailable) met++;
            if (IndustryTech.CompilerMaturity >= rules.CompilerMaturity) met++;
            progressRatio = met / (double)total;
            progressText = T($"OEM/开源发行前技术条件已满足 {met}/{total} 项", $"OEM/open-source pre-release conditions met: {met}/{total}");
            compactCurrentText = T($"当前阶段：设计 · OEM/开源条件 {met}/{total} 项", $"Current stage: Design · OEM/open-source conditions {met}/{total}");
            completionText = T("参考机型可用、内核与插件校验通过，并满足 OEM 或开源发行条件。",
                "Reference device and kernel/plugin checks pass; an OEM or open-source mode is ready.");
            if (board == null)
                blockerText = T("没有可用的参考机型。", "No reference device is available.");
            else if (!designProfile)
            {
                if ((state.Plugins & ~eng.Researched) != HardwareEngineeringPlugin.None)
                    blockerText = T("所选插件中仍有未完成研究的能力。", "Some selected plugins still need research.");
                else if (HardwareEngineeringStack.Supported(board, state.Plugins) != state.Plugins)
                    blockerText = T("参考机型不支持已选的插件组合。", "The reference device does not support the selected plugins.");
                else if (state.GuiEnabled && (!state.GuiKit || !state.Plugins.HasFlag(HardwareEngineeringPlugin.Hal)))
                    blockerText = T("启用图形桌面需要图形工具包和 HAL。", "A graphical desktop needs the graphical toolkit and HAL.");
                else if (state.Kernel != HardwareEngineeringKernel.Monitor && !state.Plugins.HasFlag(HardwareEngineeringPlugin.Preempt))
                    blockerText = T("所选内核需要抢占式多任务。", "The selected kernel needs preemptive multitasking.");
                else if (state.Kernel == HardwareEngineeringKernel.Full && !state.Plugins.HasFlag(HardwareEngineeringPlugin.Hal))
                    blockerText = T("全功能内核需要硬件抽象层（HAL）。", "The full-service kernel needs the hardware abstraction layer (HAL).");
                else
                    blockerText = T("内核、插件与参考机型组合未通过校验。", "The kernel/plugin combination does not pass validation.");
            }
            else if (!state.GuiKit)
                blockerText = T($"尚未开发图形桌面工具包（需 ¥{rules.GuiCost:N0}）。", $"Graphical toolkit not developed yet (costs ¥{rules.GuiCost:N0}).");
            else if (!state.GuiEnabled)
                blockerText = T("图形桌面尚未启用。", "The graphical desktop is not enabled.");
            else if (state.Kernel == HardwareEngineeringKernel.Monitor)
                blockerText = T("OEM 与开源发行需要非监控程序内核。", "OEM and open-source releases need a non-monitor kernel.");
            else if (!state.Plugins.HasFlag(HardwareEngineeringPlugin.Preempt) || !state.Plugins.HasFlag(HardwareEngineeringPlugin.Hal))
                blockerText = T("OEM 与开源发行需要抢占式多任务和 HAL。", "OEM and open-source releases need preemption and HAL.");
            else if (!PublishedCompilerAvailable)
                blockerText = T("尚无已发布的编译器。", "No published compiler is available.");
            else if (IndustryTech.CompilerMaturity < rules.CompilerMaturity)
                blockerText = T($"编译器成熟度 {IndustryTech.CompilerMaturity:F0}/{rules.CompilerMaturity:F0} 未达发行门槛。", $"Compiler maturity {IndustryTech.CompilerMaturity:F0}/{rules.CompilerMaturity:F0} is below the release threshold.");
            else
                blockerText = T("配置已通过校验；请检查发行条件。", "The profile passes validation; review release requirements.");
            nextText = T("在下方补齐内核、插件、图形工具包与编译器条件；内置版可直接发行。",
                "Complete kernel, plugins, toolkit and compiler below; an embedded release is available now.");
            primaryText = T("配置内核与插件", "Configure");
            primaryAction = showDesign;
        }
        else if (phase == OsStagePhase.Research)
        {
            progressRatio = nodes.Length > 0 ? knownCaps / (double)nodes.Length : 0;
            string nodeName = OsText("node." + eng.ResearchId);
            progressText = T($"内核能力 {knownCaps}/{nodes.Length} 项；正在研究：{nodeName}（第 {eng.ResearchDue} 月完成）",
                $"Kernel capabilities {knownCaps}/{nodes.Length}; researching: {nodeName} (due month {eng.ResearchDue})");
            compactCurrentText = T($"当前阶段：研发 · 内核 {knownCaps}/{nodes.Length} · 研究 {eng.ResearchId}（第 {eng.ResearchDue} 月）",
                $"Current stage: R&D · kernels {knownCaps}/{nodes.Length} · research {eng.ResearchId} (month {eng.ResearchDue})");
            completionText = T("完成当前内核研究，并使 OEM 或开源发行技术就绪。",
                "Finish the current kernel research and ready an OEM or open-source mode.");
            blockerText = T($"内核研究进行中：{nodeName}（第 {eng.ResearchDue} 月完成）。",
                $"Kernel research in progress: {nodeName} (due month {eng.ResearchDue}).");
            // Narrow cards keep one line; the node name already appears in the current-stage line.
            if (compact) blockerText = T($"内核研究进行中：第 {eng.ResearchDue} 月完成。",
                $"Kernel research in progress: due month {eng.ResearchDue}.");
            else if (!designProfile) blockerText += " " + T("配置也尚未通过校验。", "The profile also does not pass validation.");
            nextText = T("等待研究完成，或前往研究组合调整优先级。",
                "Wait for research, or open the research portfolio to adjust priorities.");
            primaryText = Loc.Tr("research_portfolio.heading");
            primaryAction = () => ShowIndustryDesk("technology");
        }
        else if (phase == OsStagePhase.Certification)
        {
            var nextOem = stageOems.FirstOrDefault(device => !(state.Drivers.TryGetValue(device.Id, out var driver) && driver.Generation == state.DriverGeneration));
            progressRatio = stageOems.Length > 0 ? stageCertified / (double)stageOems.Length : 1;
            progressText = T($"已认证 {stageCertified}/{stageOems.Length} 台 OEM 机型（驱动代际 {state.DriverGeneration}）",
                $"Certified {stageCertified}/{stageOems.Length} OEM models (driver generation {state.DriverGeneration})");
            compactCurrentText = T($"当前阶段：认证 · OEM 已认证 {stageCertified}/{stageOems.Length}（代际 {state.DriverGeneration}）",
                $"Current stage: Certify · OEM certified {stageCertified}/{stageOems.Length} (gen {state.DriverGeneration})");
            completionText = T("为当前驱动代际的全部可认证 OEM 机型完成认证。",
                "Certify all eligible OEM models for the current driver generation.");
            if (_res.Money < certCost)
            {
                blockerText = T($"资金不足：认证一台需 ¥{certCost:N0}，现有 ¥{_res.Money:N0}。", $"Not enough funds: certification costs ¥{certCost:N0}; available ¥{_res.Money:N0}.");
                nextText = T("在下方查看认证机型与预付款说明。", "Review OEM models and prepaid support terms below.");
                primaryText = T("查看认证设备", "View options");
                primaryAction = showLaunch;
            }
            else if (nextOem != null && state.CanCertify(nextOem.Id, nextOem.Board))
            {
                blocked = false;
                blockerText = T("无；可认证下一台。", "None; ready to certify the next model.");
                nextText = T($"认证 {nextOem.Name}（¥{certCost:N0}），或从下方选择其他机型。",
                    $"Certify {nextOem.Name} (¥{certCost:N0}), or choose another model below.");
                primaryText = T("认证下一台", "Certify next");
                var certifyTarget = nextOem;
                primaryAction = () => { state.Certify(GameMonth, certifyTarget.Id, certifyTarget.Players, certifyTarget.Board, rules, OsPay); showLaunch(); };
            }
            else
            {
                blockerText = T("没有可认证的 OEM 机型，请检查发行配置。", "No OEM model can be certified; check the release profile.");
                nextText = T("在下方查看发行与驱动认证。", "Review distribution and driver certification below.");
                primaryText = T("查看认证设备", "View options");
                primaryAction = showLaunch;
            }
        }
        else if (phase == OsStagePhase.Release)
        {
            if (release == null)
            {
                var affordableModes = stageModes.Where(mode => _res.Money >= rules.ReleaseCost).ToArray();
                string modeNames = string.Join(" / ", stageModes.Select(mode => OsText("model." + mode)));
                progressText = T($"技术条件已满足 {stageModes.Length} 种发行模式：{modeNames}", $"Technical requirements met for {stageModes.Length} modes: {modeNames}");
                compactCurrentText = T($"当前阶段：发行 · 可发行 {stageModes.Length} 种：{modeNames}", $"Current stage: Release · {stageModes.Length} modes: {modeNames}");
                completionText = T($"选择发行模式并支付发布费 ¥{rules.ReleaseCost:N0}，生成首个发行版。",
                    $"Choose a mode and pay the ¥{rules.ReleaseCost:N0} release fee to create the first release.");
                if (_res.Money < rules.ReleaseCost)
                {
                    blockerText = T($"资金不足：发布费 ¥{rules.ReleaseCost:N0}，现有 ¥{_res.Money:N0}，还差 ¥{rules.ReleaseCost - _res.Money:N0}。",
                        $"Not enough funds: fee ¥{rules.ReleaseCost:N0}, available ¥{_res.Money:N0}, short ¥{rules.ReleaseCost - _res.Money:N0}.");
                    nextText = T("在下方查看发行条件，资金足够后选择模式。", "Review release requirements below; choose a mode when funds are available.");
                    primaryText = T("查看发行条件", "View release terms");
                    primaryAction = showLaunch;
                }
                else if (affordableModes.Length == 1)
                {
                    blocked = false;
                    var mode = affordableModes[0];
                    blockerText = T("无；可立即发行。", "None; ready to release.");
                    nextText = T($"发行方式：{OsText("model." + mode)}；发行后按需认证 OEM 并月结。",
                        $"Mode: {OsText("model." + mode)}; certify OEM models as needed and settle monthly.");
                    primaryText = T("立即发行", "Release now");
                    primaryAction = () => {
                        ObserveOperatingSystemContracts();
                        if (state.Publish(GameMonth, mode, board, eng.Researched, IndustryTech.CompilerMaturity, PublishedCompilerAvailable, rules, OsPay))
                            PublishOpenCoreTechnology(state.Release);
                        showLaunch();
                    };
                }
                else
                {
                    blockerText = T("无；可在下方选择任一可发行模式。", "None; choose any available mode below.");
                    nextText = T("在下方选择发行模式，随后按需认证 OEM 并月结。",
                        "Choose a mode below, then certify OEM models as needed and settle monthly.");
                    primaryText = T("选择发行模式", "Choose mode");
                    primaryAction = showLaunch;
                }
            }
            else if (release.DriverGeneration != state.DriverGeneration)
            {
                progressText = T($"已发行 r{release.Revision}；驱动代际 {release.DriverGeneration} 落后于当前 {state.DriverGeneration}。",
                    $"Released r{release.Revision}; driver generation {release.DriverGeneration} lags behind current {state.DriverGeneration}.");
                compactCurrentText = T($"当前阶段：发行 · 驱动代际 {release.DriverGeneration}→{state.DriverGeneration} 需重发",
                    $"Current stage: Release · driver generation {release.DriverGeneration}→{state.DriverGeneration} needs republish");
                completionText = T("重新发行当前配置，同步驱动代际后再认证。",
                    "Republish the current profile, then recertify for the new driver generation.");
                blockerText = T("驱动代际不一致，现有认证与预装不生效。", "Driver generations differ; certifications and preloads will not apply.");
                nextText = T("在下方重新发行，然后认证当前代际 OEM 机型。",
                    "Republish below, then certify OEM models for the current generation.");
                primaryText = T("查看发行与认证", "View distribution");
                primaryAction = showLaunch;
            }
            else
            {
                progressText = T($"已发行 r{release.Revision} · {OsText("model." + release.Distribution)}；等待首次发行后月结。",
                    $"Released r{release.Revision} · {OsText("model." + release.Distribution)}; awaiting the first post-release monthly settlement.");
                compactCurrentText = T($"当前阶段：发行 · r{release.Revision} 等待首次发行后月结", $"Current stage: Release · r{release.Revision} awaiting first post-release settlement");
                completionText = T("推进到下个月完成首次发行后结算。",
                    "Advance to the next month to complete the first post-release settlement.");
                blocked = false;
                blockerText = T("无；首次发行后月结后进入维护阶段。", "None; maintenance begins after the first post-release settlement.");
                nextText = T("在下方查看发行与认证；推进月份后查看发行后结算。",
                    "Review distribution below; advance a month to see the post-release settlement.");
                primaryText = T("查看发行与认证", "View distribution");
                primaryAction = showLaunch;
            }
        }
        else
        {
            progressText = T($"运行维护中 · 已结算至第 {state.LastMonth} 月 · 发行版 r{release.Revision}",
                $"In maintenance · settled through month {state.LastMonth} · release r{release.Revision}");
            compactCurrentText = T($"当前阶段：维护 · 已结算至第 {state.LastMonth} 月 · r{release.Revision}",
                $"Current stage: Maintain · settled through month {state.LastMonth} · r{release.Revision}");
            completionText = T("持续月结，保持驱动代际与发行版一致。",
                "Continue monthly settlement and keep the driver generation aligned.");
            if (release.Distribution == IndustryOsDistribution.OpenCore && GameMonth < state.ReviewUntil)
            {
                blockerText = T($"强制开放审查至第 {state.ReviewUntil} 月，期间不能恢复服务捆绑。",
                    $"Mandatory open-access review through month {state.ReviewUntil}; no proprietary bundling before then.");
                nextText = T("在下方查看服务捆绑与审查限制。",
                    "Review service bundling and the review restriction below.");
            }
            else if (researchActive)
            {
                blockerText = T($"新内核研究进行中：{OsText("node." + eng.ResearchId)}（第 {eng.ResearchDue} 月完成）。",
                    $"New kernel research in progress: {OsText("node." + eng.ResearchId)} (due month {eng.ResearchDue}).");
                nextText = T("等待研究完成，再发行下一修订并认证驱动。",
                    "Wait for research, then publish the next revision and certify drivers.");
            }
            else
            {
                blocked = false;
                blockerText = T("无；按现有月结规则持续维护。", "None; maintenance continues under existing settlement rules.");
                nextText = T("在下方查看结算与维护设置。", "Review settlement and maintenance settings below.");
            }
            primaryText = T("查看维护与结算", "View maintenance");
            primaryAction = showLaunch;
        }

        int currentSize = compact ? 14 : 17;
        int detailSize = compact ? 12 : 14;
        if (string.IsNullOrEmpty(compactCurrentText)) compactCurrentText = StageName(phase) + " · " + progressText;
        var currentLabel = WorkspaceUi.Text(compact
            ? compactCurrentText
            : T("当前阶段：", "Current stage: ") + StageName(phase) + " · " + T("当前进度：", "Progress: ") + progressText,
            currentSize, WorkspaceUi.Ink);
        currentLabel.Name = "OsStageCurrent";
        card.AddChild(currentLabel);
        if (progressRatio is double ratio && !compact)
        {
            var bar = WorkspaceUi.Progress(ratio);
            bar.Name = "OsStageProgressBar";
            card.AddChild(bar);
        }
        string hardwareNoticeFull = noOsCandidates ? OsText("hardwarePrereq") : noArch2 ? OsText("certUnavailable") : null;
        // The default stage header is a compact summary. Full explanations live behind the
        // explicit details toggle (and the primary tooltip), so the page viewport stays large.
        if (expanded)
        {
            var completionLabel = WorkspaceUi.Text(T("完成条件：", "Completion: ") + completionText, detailSize, WorkspaceUi.Ink);
            completionLabel.Name = "OsStageCompletion";
            card.AddChild(completionLabel);
            var blockerLabel = WorkspaceUi.Text(T("阻塞原因：", "Blocker: ") + blockerText, detailSize, blocked ? WorkspaceUi.Warn : WorkspaceUi.Muted);
            blockerLabel.Name = "OsStageBlocker";
            card.AddChild(blockerLabel);
            if (!string.IsNullOrEmpty(hardwareNoticeFull))
            {
                var noticeLabel = WorkspaceUi.Text(hardwareNoticeFull, detailSize, WorkspaceUi.Warn);
                noticeLabel.Name = "OsStageHardwareNotice";
                noticeLabel.TooltipText = hardwareNoticeFull;
                noticeLabel.AccessibilityDescription = hardwareNoticeFull;
                noticeLabel.MouseFilter = Control.MouseFilterEnum.Stop;
                card.AddChild(noticeLabel);
            }
            var nextLabel = WorkspaceUi.Text(T("下一步：", "Next step: ") + nextText, detailSize, WorkspaceUi.Ink);
            nextLabel.Name = "OsStageNext";
            card.AddChild(nextLabel);
        }
        var actions = new HBoxContainer { Name = "OsStageActions", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        actions.AddThemeConstantOverride("separation", 6);
        card.AddChild(actions);
        var primary = WorkspaceUi.ActionButton(primaryText, () => primaryAction?.Invoke(), primary: true);
        primary.Name = "OsStagePrimaryAction";
        primary.AccessibilityName = primaryText;
        primary.TooltipText = T("完成条件：", "Completion: ") + completionText + "\n" +
            T("阻塞原因：", "Blocker: ") + blockerText + "\n" +
            T("下一步：", "Next step: ") + nextText + (string.IsNullOrEmpty(hardwareNoticeFull) ? "" : "\n" + hardwareNoticeFull);
        primary.AccessibilityDescription = primary.TooltipText;
        primary.CustomMinimumSize = new Vector2(150, 34);
        primary.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        actions.AddChild(primary);
        var toggle = WorkspaceUi.ActionButton(expanded ? T("收起 ▴", "Hide ▴") : T("详情 ▾", "Details ▾"), () => toggleDetails());
        toggle.Name = "OsStageDetailsToggle";
        toggle.AccessibilityName = expanded ? T("收起阶段详情", "Hide stage details") : T("展开阶段详情", "Show stage details");
        toggle.TooltipText = T("展开或收起完整的完成条件、阻塞原因、硬件前置与下一步。", "Show or hide the full completion, blocker, hardware prerequisite and next-step explanation.");
        actions.AddChild(toggle);
        toggle.CustomMinimumSize = new Vector2(72, 34);
        toggle.AutowrapMode = TextServer.AutowrapMode.Off;
    }
}
