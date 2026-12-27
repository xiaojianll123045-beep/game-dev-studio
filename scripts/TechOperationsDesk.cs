using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string OperationsTitle => Loc.UiText("生态与维护", "Ecosystem & maintenance");

    internal void OpenTechOperationsDesk()
    {
        if (!EraShowsApp("research")) return;
        var panel = MakeWorkspaceWindow(OperationsTitle, new(1100, 720), new(450, 390));
        panel.Name = "TechOperationsDesk";
        new OperationsView(this, panel).Open();
    }

    private sealed class OperationsView(GameManager game, Panel panel)
    {
        private sealed record Entry(string Key, string Title, string Summary, Action<VBoxContainer> Show);
        private static string T(string zh, string en) => Loc.UiText(zh, en);
        private static string Cash(object amount) => Loc.TrF("ui.money", amount);
        private readonly string[] tabs = [T("技术资产", "Tech assets"), T("设备与预装", "Devices & OEM"),
            T("兼容研发", "Compatibility"), T("平台策略", "Platform policy"), T("产品维护", "Maintenance")];
        private readonly string[] empty = [T("暂无技术资产", "No assets available"), T("市场暂无设备", "No devices on the market"),
            T("暂无可研究的系统组合", "No system pairs available for research"),
            T("发行自有系统后可制定平台策略", "Release your own OS to set platform policy"),
            T("暂无需要维护的产品", "No products to maintain")];
        private readonly VBoxContainer list = WorkspaceUi.Stack(6), detail = WorkspaceUi.Stack(8);
        private readonly LineEdit search = new() { ClearButtonEnabled = true, PlaceholderText = Loc.Tr("research_tree.search"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        private readonly Label receipt = WorkspaceUi.Text("");
        private readonly List<Button> nav = new();
        private Entry[] rows = [], filtered = [];
        private int tab, month, page;
        private const int PageSize = 10;
        private string selected;
        private ScrollContainer details;

        private static ScrollContainer Pane(Container parent, Control child, float weight)
        {
            var scroll = new ScrollContainer { FollowFocus = true, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill,
                SizeFlagsStretchRatio = weight };
            parent.AddChild(scroll);
            scroll.AddChild(child);
            return scroll;
        }

        private Button ButtonIn(Container parent, string caption, Action click, bool primary = false)
        {
            Button button = null;
            button = WorkspaceUi.ActionButton(caption, () => {
                if (button.IsInsideTree() && !button.IsQueuedForDeletion() && game.IsTopManagementPanel(panel)) click();
            }, primary);
            button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            parent.AddChild(button);
            return button;
        }

        internal void Open()
        {
            var body = WorkspaceUi.Body(panel);
            body.OffsetTop = game.UIScale * (ManagementHeaderHeight + 7);
            var bar = new HBoxContainer(); body.AddChild(bar);
            for (int i = 0; i < tabs.Length; i++)
            {
                int index = i;
                var button = ButtonIn(bar, tabs[i], () => {
                    tab = index; selected = null; search.Text = ""; Reload();
                });
                button.Name = "OperationsTab" + index;
                nav.Add(button);
            }
            var tools = new HBoxContainer(); body.AddChild(tools); tools.AddChild(search);
            search.SizeFlagsStretchRatio = 3;
            ButtonIn(tools, T("刷新报价", "Refresh quotes"), () => Reload());
            body.AddChild(receipt);
            var split = new BoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
            body.AddChild(split);
            var catalog = Pane(split, list, 1);
            details = Pane(split, detail, 2);
            void Layout() => split.Vertical = body.Size.X < 760;
            body.Resized += Layout; Layout();
            search.TextChanged += _ => { selected = null; Filter(); catalog.ScrollVertical = 0; };
            var timer = new Timer { WaitTime = .5 }; panel.AddChild(timer);
            timer.Timeout += () => {
                if (month != game.GameMonth && game.IsTopManagementPanel(panel) && !game._closingMonth &&
                    !WorkspaceUi.HasPendingButtonPress(body)) Reload(T("已更新本月报价", "Quotes updated for this month"));
            };
            timer.Start(); Reload();
        }

        private void Reload(string message = "", bool failed = false)
        {
            month = game.GameMonth;
            receipt.Text = message; receipt.Visible = message.Length > 0;
            receipt.AddThemeColorOverride("font_color", failed ? WorkspaceUi.Warn : WorkspaceUi.Accent);
            for (int i = 0; i < nav.Count; i++) WorkspaceUi.ButtonStyle(nav[i], i == tab);
            rows = (tab switch { 0 => Assets(), 1 => Devices(), 2 => Runtime(), 3 => Network(), _ => Maintenance() }).ToArray();
            Filter();
        }

        private void Filter()
        {
            var query = search.Text.Trim();
            filtered = rows.Where(x => x.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                x.Summary.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
            int index = Math.Max(0, Array.FindIndex(filtered, x => x.Key == selected));
            page = index / PageSize;
            Select(filtered.ElementAtOrDefault(index));
        }

        private void Select(Entry entry)
        {
            selected = entry?.Key; WorkspaceUi.Clear(list); WorkspaceUi.Clear(detail);
            details.ScrollVertical = 0;
            if (entry == null)
            {
                WorkspaceUi.Heading(detail, tabs[tab], rows.Length == 0 ? empty[tab] : T("没有匹配项", "No matches"));
                return;
            }
            int pages = (filtered.Length + PageSize - 1) / PageSize;
            var pager = new HBoxContainer(); list.AddChild(pager);
            void Move(int delta) { page += delta; Select(filtered[page * PageSize]); }
            ButtonIn(pager, "‹", () => Move(-1)).Disabled = page == 0;
            pager.AddChild(WorkspaceUi.Text($"{page + 1} / {pages}   ·   {filtered.Length:N0}"));
            ButtonIn(pager, "›", () => Move(1)).Disabled = page + 1 == pages;
            foreach (var item in filtered.Skip(page * PageSize).Take(PageSize))
                ButtonIn(list, item.Title + "\n" + item.Summary, () => Select(item), item.Key == selected);
            WorkspaceUi.Heading(detail, entry.Title, entry.Summary);
            entry.Show(detail);
        }

        private static void Note(Container parent, string text, bool warn = false) =>
            parent.AddChild(WorkspaceUi.Text(text, color: warn ? WorkspaceUi.Warn : WorkspaceUi.Ink));

        private void Offer(Container parent, string label, string price, string reason, Func<bool> execute)
        {
            bool allowed = string.IsNullOrWhiteSpace(reason);
            var card = WorkspaceUi.Card(parent, rail: allowed ? WorkspaceUi.Accent : WorkspaceUi.Muted);
            WorkspaceUi.Heading(card, label, price);
            if (!allowed) { Note(card, reason, true); return; }
            ButtonIn(card, T("确认", "Confirm") + " · " + label, () => {
                string target = filtered.FirstOrDefault(e => e.Key == selected)?.Title;
                bool ok = month == game.GameMonth && !game._gameOver && !game._closingMonth && !game.ModDecisionReadOnly && execute();
                Reload(target + " · " + label + " — " + (ok ? T("已执行", "Applied") :
                    T("未执行，请核对最新条件和资金", "Not applied. Check current terms and funds.")), !ok);
            }, true);
        }

        private static void Pick(Container parent, string caption, string[] names, int current, Action<int> change)
        {
            var row = new HBoxContainer(); parent.AddChild(row);
            row.AddChild(WorkspaceUi.Text(caption));
            var picker = new OptionButton { FitToLongestItem = false, ClipText = true, AccessibilityName = caption,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            Theme.StyleOptionButton(picker); row.AddChild(picker);
            foreach (string name in names) picker.AddItem(name);
            current = Math.Clamp(current, 0, names.Length - 1);
            picker.Select(current); picker.TooltipText = names[current];
            picker.ItemSelected += i => { picker.TooltipText = names[(int)i]; change((int)i); };
        }

        private IEnumerable<Entry> Assets()
        {
            foreach (var asset in TechnicalAssetPortfolio.Catalog)
            {
                var id = asset.Id;
                double level = game.TechnicalAssets.Level(id);
                string name = Loc.HasKey(asset.NameKey) ? Loc.Tr(asset.NameKey) : id switch
                {
                    TechnicalAssetPortfolio.Rendering => T("渲染技术", "Rendering"),
                    TechnicalAssetPortfolio.Input => T("输入设备支持", "Input support"),
                    TechnicalAssetPortfolio.Audio => T("音频技术", "Audio"),
                    TechnicalAssetPortfolio.Assets => T("资源处理", "Asset processing"),
                    TechnicalAssetPortfolio.Testing => T("测试工具", "Testing tools"),
                    TechnicalAssetPortfolio.Build => T("构建工具", "Build tools"),
                    TechnicalAssetPortfolio.Network => T("网络技术", "Networking"),
                    TechnicalAssetPortfolio.Portability => T("跨平台移植", "Cross-platform porting"),
                    _ => id
                };
                yield return new(id, name, T("成熟度", "Maturity") + $" {level:P1}", parent =>
                {
                    parent.AddChild(WorkspaceUi.Progress(level));
                    if (game.TechnicalAssets.Pending(id) is { } order)
                    {
                        Note(parent, T("研发剩余工作量", "Research work remaining") + $" {order.RemainingWork:N1} / {order.TotalWork:N1}");
                        if (order.TotalWork > 0) parent.AddChild(WorkspaceUi.Progress(1 - (double)order.RemainingWork / (double)order.TotalWork));
                    }
                    foreach (var mode in new[] { TechnicalAssetAcquisition.Research, TechnicalAssetAcquisition.License })
                    {
                        var q = game.QuoteTechnicalAsset(id, mode);
                        Offer(parent, mode == TechnicalAssetAcquisition.Research ? T("自主研发", "In-house R&D") : T("购买授权", "License"),
                            $"{Cash(q.Cost)} · {q.Months} {T("个月", "months")} · {q.CurrentLevel:P1} → {q.ProjectedLevel:P1}",
                            q.Allowed ? null : Block(q.BlockReasonKey), () => game.TryAcquireTechnicalAsset(id, mode));
                    }
                });
            }
        }

        private static string Block(string key) => key switch
        {
            "tech.assets.unavailable" => T("当前无法获取这项技术", "This technology is currently unavailable"),
            "tech.assets.research_pending" => T("这项技术已在研发中", "Research is already underway"),
            "tech.assets.at_capacity" => T("无法进一步提升成熟度", "No further maturity gain"),
            "tech.assets.license_unavailable" => T("暂无兼容的授权供应商", "No compatible license provider available"),
            _ => string.IsNullOrWhiteSpace(key) ? Loc.Tr("fix.f12.unavailable") : Loc.Tr(key)
        };
        private string SystemTitle(string id) => game.OsProjects.FindProduct(id)?.Name ?? game.FindAnnualPlatform(id)?.Name ??
            (TechHistoryCatalog.Current.FindSystem(id) is { } system ? Loc.Tr(system.NameKey) : id);

        private IEnumerable<Entry> Runtime()
        {
            foreach (var r in game.GetPlayerOsRuntimeResearchOptions())
            {
                var mode = r.Mode switch { OsRuntimeMode.CompatibilityLayer => T("兼容层", "Compatibility layer"),
                    OsRuntimeMode.InstructionTranslation => T("指令翻译", "Instruction translation"),
                    _ => T("模拟器", "Emulator") };
                yield return new($"{r.HostSystemId}/{r.HostMajor}/{r.TargetSystemId}/{r.TargetMajor}/{r.Mode}",
                    $"{SystemTitle(r.HostSystemId)} {r.HostMajor} → {SystemTitle(r.TargetSystemId)} {r.TargetMajor}", mode, parent =>
                {
                    var q = game.PreviewPlayerOsRuntimeResearch(r.HostSystemId, r.HostMajor, r.TargetSystemId, r.TargetMajor, r.Mode);
                    Note(parent, T("最低配置", "Minimum hardware") + $" · {q.MinimumAddressBits} bit · {q.MinimumRamBytes:N0} B" +
                        (q.RequiresMmu ? " · MMU" : ""));
                    Note(parent, T("预计性能", "Expected performance") + $" {q.EstimatedPerformance:P1}");
                    parent.AddChild(WorkspaceUi.Progress((double)q.EstimatedPerformance));
                    Note(parent, T("功能覆盖", "Feature coverage") + $" {q.EstimatedFeatureCoverage:P1}");
                    parent.AddChild(WorkspaceUi.Progress((double)q.EstimatedFeatureCoverage));
                    Offer(parent, mode, $"{Cash(q.Fee)} · {q.PersonYears:N2} {T("人年", "person-years")}",
                        q.Available ? null : Block(q.Error), () => game.TryStartPlayerOsRuntimeResearch(
                            r.HostSystemId, r.HostMajor, r.TargetSystemId, r.TargetMajor, r.Mode));
                });
            }
        }

        private IEnumerable<Entry> Devices()
        {
            var systems = game.OsProjects.Products.SelectMany(p => p.Versions.Where(v => v.ReleasedMonth <= game.GameMonth),
                (p, v) => (p.Id, p.Name, v.Major, v.Patch, v.Number, v.ReleasedMonth))
                .OrderByDescending(x => x.ReleasedMonth).ThenByDescending(x => x.Major).ThenByDescending(x => x.Patch)
                .DistinctBy(x => (x.Id, x.Major)).ToArray();
            string documentation = T("驱动文档", "Driver documentation");
            string[] terms = [T("沿用许可规则", "Follow license terms"), T("开放", "Open"), T("拒绝", "Deny access")];
            foreach (var os in systems.Where(s => game.OsProjects.FindProduct(s.Id)?.HasFirstPartyAccess(ProductResearchCompany) == true))
            {
                bool? open = game.ReadOemDriverDocumentation(os.Id, os.Major);
                int current = open == null ? 0 : open.Value ? 1 : 2;
                yield return new($"docs/{os.Id}/{os.Major}", $"{os.Name} {os.Number}", documentation + " · " + terms[current], parent =>
                {
                    Note(parent, T("此设置适用于该系统主版本的所有设备。", "This setting applies to all devices on this major OS version."));
                    foreach (int choice in Enumerable.Range(0, terms.Length).Where(i => i != current))
                        Offer(parent, terms[choice], documentation + " · " + terms[current] + " → " + terms[choice], null,
                            () => game.TrySetOemDriverDocumentation(os.Id, os.Major, choice == 0 ? null : choice == 1));
                });
            }
            foreach (var d in game.ReadOemEcosystemListings().OrderByDescending(d => d.Units))
                yield return new($"{d.HardwareId}/{d.Region}/{d.Form}", d.HardwareName, $"{d.Region} · {d.Units:N0}", parent =>
                {
                    var mix = WorkspaceUi.Card(parent);
                    WorkspaceUi.Heading(mix, T("系统装机分布", "Installed systems"));
                    foreach (var install in d.Installs.OrderByDescending(i => i.Share))
                    {
                        string name = install.IsBare ? T("裸机", "Bare hardware") : $"{SystemTitle(install.SystemId)} {install.MajorVersion}";
                        Note(mix, $"{name} · {install.Units:N0} · {install.Share:P1}");
                        mix.AddChild(WorkspaceUi.Progress(install.Share));
                    }
                    if (d.Units == 0) Note(mix, T("暂无装机", "No installations yet"));
                    if (systems.Length == 0) { Note(parent, T("暂无已发行系统", "No released systems")); return; }
                    var offers = WorkspaceUi.Stack();
                    void Preview(int index)
                    {
                        WorkspaceUi.Clear(offers);
                        var os = systems[index];
                        foreach (var action in new[] { OemActionKind.Adapt, OemActionKind.FundDrivers, OemActionKind.SignPreinstall })
                        {
                            var q = game.PreviewOemAction(os.Id, os.Major, d.HardwareId, d.Region, action);
                            string label = action switch { OemActionKind.Adapt => T("自研驱动", "Develop drivers in-house"),
                                OemActionKind.FundDrivers => T("资助厂商研发驱动", "Fund vendor driver development"),
                                _ => T("签订区域预装协议", "Sign regional OEM agreement") };
                            string actionTerms = action == OemActionKind.SignPreinstall
                                ? (q.UnitFee is { } fee ? $"{d.Region} · {T("单台授权费", "Royalty per unit")} ¥{fee:N2}" : d.Region)
                                : $"{Cash(q.Funding)} · {q.PersonYears:N2} {T("人年", "person-years")}";
                            Offer(offers, label + " · " + os.Name + " " + os.Number, actionTerms,
                                q.BlockReason, () => game.TryOemAction(os.Id, os.Major, d.HardwareId, d.Region, action));
                        }
                    }
                    Pick(parent, T("系统版本", "OS version"), systems.Select(s => $"{s.Name} {s.Number}").ToArray(), 0, Preview);
                    parent.AddChild(offers); Preview(0);
                });
        }

        private IEnumerable<Entry> Network()
        {
            foreach (var row in game.ReadPlatformNetwork())
                yield return new(row.SystemId, row.Name, $"{T("装机量", "Installs")} {row.InstalledUnits:N0} · {T("软件", "Titles")} {row.SoftwareTitles:N0}", parent =>
                {
                    Note(parent, $"{T("开发者支持", "Developer support")} ×{row.DeveloperSupport:N2} · {T("消费者", "Consumers")} ×{row.ConsumerMultiplier:N2} · OEM ×{row.OemMultiplier:N2}");
                    Note(parent, $"{T("上次月费", "Last monthly cost")} {Cash(row.LastMonthlyCost)} · {T("抽成收入", "Commission revenue")} {Cash(row.LastRoyaltyRevenue)}");
                    if (row.FundingInterrupted) Note(parent, T("资金中断", "Funding interrupted"), true);
                    var form = WorkspaceUi.Card(parent);
                    var offer = WorkspaceUi.Stack();
                    var draft = row.Policy;
                    void Update(PlatformNetworkPolicy next)
                    {
                        draft = next; WorkspaceUi.Clear(offer);
                        var q = game.QuotePlatformNetwork(row.SystemId, next);
                        Note(offer, $"{T("预计开发者支持", "Projected developer support")} ×{q.DeveloperMultiplier:N2}");
                        if (q.ExclusiveUntilMonth > month) Note(offer, T("独占至", "Exclusive until") + " " + game.FormatStudioDate(q.ExclusiveUntilMonth, 0));
                        if (q.CompatibilityUntilMonth > month) Note(offer, T("兼容承诺至", "Compatibility through") + " " + game.FormatStudioDate(q.CompatibilityUntilMonth, 0));
                        Offer(offer, T("应用平台策略", "Apply platform policy"),
                            $"{T("首付", "Upfront")} {Cash(q.UpfrontCost)} · {T("月费", "Monthly")} {Cash(q.MonthlyCost)}",
                            q.Available ? null : Block(q.Reason), () => game.TrySetPlatformNetwork(row.SystemId, next));
                    }
                    string[] levels = [T("关闭", "Off"), "1", "2", "3"];
                    Pick(form, T("开发补贴", "Subsidies"), levels, draft.SubsidyLevel, i => Update(draft with { SubsidyLevel = i }));
                    Pick(form, T("免费工具", "Free tools"), levels, draft.ToolLevel, i => Update(draft with { ToolLevel = i }));
                    Pick(form, T("编译器资助", "Compiler funding"), levels, draft.CompilerLevel, i => Update(draft with { CompilerLevel = i }));
                    Pick(form, T("商店抽成", "Store commission"), Enumerable.Range(0, 31).Select(i => i + "%").ToArray(),
                        draft.RoyaltyPercent, i => Update(draft with { RoyaltyPercent = i }));
                    Pick(form, T("开放源代码", "Open source"), [levels[0], T("启用", "On")], draft.OpenSource ? 1 : 0, i => Update(draft with { OpenSource = i == 1 }));
                    Pick(form, T("独占月数（需同时收购）", "Exclusive months (requires acquisition)"), ["0", "6", "12"], Math.Clamp(draft.ExclusiveMonths / 6, 0, 2), i => Update(draft with { ExclusiveMonths = i * 6 }));
                    Pick(form, T("兼容承诺月数", "Compatibility months"), ["0", "12", "24", "36"], Math.Clamp(draft.CompatibilityMonths / 12, 0, 3), i => Update(draft with { CompatibilityMonths = i * 12 }));
                    var targets = row.AcquisitionCandidates;
                    Pick(form, T("收购", "Acquire"), targets.Select(a => $"{a.Name} · {Cash(a.Cost)}").Prepend(T("无", "None")).ToArray(),
                        0, i => Update(draft with { AcquisitionId = i == 0 ? null : targets[i - 1].Id }));
                    parent.AddChild(offer); Update(draft);
                });
        }

        private static string PolicyName(TechMaintenancePolicy policy) => policy switch
        {
            TechMaintenancePolicy.Full => T("全面维护", "Full support"),
            TechMaintenancePolicy.FixesOnly => T("仅修复", "Fixes only"),
            TechMaintenancePolicy.Frozen => T("冻结", "Freeze"),
            TechMaintenancePolicy.EndOfService => T("停止服务", "End of service"),
            TechMaintenancePolicy.Outsourced => T("外包维护", "Outsource maintenance"),
            TechMaintenancePolicy.FinalCompatibility => T("最终兼容版", "Final compatibility release"),
            _ => Loc.Tr("fix.f12.unavailable")
        };

        private IEnumerable<Entry> Maintenance()
        {
            foreach (var row in game.TechMaintenanceRows().OrderByDescending(r => r.Risk))
                yield return new(row.ProductId, row.Name, $"{PolicyName(row.Policy)} · {T("风险", "Risk")} {row.Risk:P1}", parent =>
                {
                    Note(parent, T("积压工作量", "Backlog") + $" {row.Backlog:N2}");
                    if (row.LastMonth is int last && last >= 0) Note(parent, T("上次结算", "Last settlement") + " · " + game.FormatStudioDate(last, 0));
                    if (row.FinalCompatibilityMonth is { } final) Note(parent, PolicyName(TechMaintenancePolicy.FinalCompatibility) + " · " + game.FormatStudioDate(final, 0));
                    var issues = new List<string>();
                    void Flag(TechMaintenanceIssues flag, string label) { if (row.Issues.HasFlag(flag)) issues.Add(label); }
                    Flag(TechMaintenanceIssues.SystemUpdate, T("系统更新", "System update"));
                    Flag(TechMaintenanceIssues.CompilerUnavailable, T("编译器不可用", "Compiler unavailable"));
                    Flag(TechMaintenanceIssues.LegacyHardware, T("旧硬件", "Legacy hardware"));
                    Flag(TechMaintenanceIssues.EngineVersion, T("引擎版本", "Engine version"));
                    Flag(TechMaintenanceIssues.Staffing, T("人手不足", "Understaffed"));
                    Flag(TechMaintenanceIssues.Unfunded, T("经费不足", "Underfunded"));
                    if (issues.Count > 0) Note(parent, string.Join(" · ", issues), true);
                    foreach (var policy in Enum.GetValues<TechMaintenancePolicy>())
                    {
                        var q = game.PreviewTechMaintenance(row.ProductId, policy);
                        var period = policy == TechMaintenancePolicy.FinalCompatibility ? T("一次性", "One-time") : T("月费", "Monthly");
                        string reason = q.Block switch {
                            TechMaintenanceBlock.ReadOnly => T("只读", "Read only"),
                            TechMaintenanceBlock.Unchanged => T("当前策略", "Current policy"),
                            TechMaintenanceBlock.NoFunds => T("资金不足", "Insufficient funds"),
                            TechMaintenanceBlock.Unbuildable => T("无法构建", "Cannot build"),
                            TechMaintenanceBlock.ServiceContract => T("受服务合同限制", "Restricted by service contract"),
                            TechMaintenanceBlock.WorkInProgress => T("有未完成的工作", "Work in progress"),
                            _ => Loc.Tr("fix.f12.unavailable") };
                        string effect = policy switch
                        {
                            TechMaintenancePolicy.EndOfService => T("停服可能降低用户信任。有服务合约时须按约通知并退场。",
                                "Ending service can reduce trust. Existing contracts require notice and wind-down."),
                            TechMaintenancePolicy.FinalCompatibility => T("保存系统、语言及版本、指令集和引擎的兼容快照。",
                                "Preserves a snapshot of systems, language versions, instruction sets and engines."),
                            _ => ""
                        };
                        Offer(parent, PolicyName(policy), $"{period} {Cash(q.Cost)} · {T("含测试费", "Includes QA")} {Cash(q.QaCost)}\n" +
                            $"{T("风险", "Risk")} {q.Risk:P1} · {T("口碑", "Reputation")} {q.ReputationImpact:+0.000;-0.000;0}" +
                            (effect.Length == 0 ? "" : "\n" + effect),
                            q.CanApply ? null : reason, () => game.TrySetTechMaintenance(row.ProductId, policy));
                    }
                });
        }
    }
}
