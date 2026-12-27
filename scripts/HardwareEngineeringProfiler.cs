using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed record HardwareEngineeringTarget(string Id, string Name, IndustryHardwareBlueprint Board, double Raw, long Players, bool Own, bool Archived, bool Cross, bool ThermalBlocked = false);
    private IEnumerable<HardwareEngineeringTarget> EngineeringDevices()
    {
        var boardDraft = OsHardwareReady(Hardware.Draft) ? Hardware.Draft : new IndustryHardwareBlueprint();
        bool cross = HardwareCross(PreviousHardware(boardDraft), boardDraft);
        var draft = HardwareQuote(boardDraft, 1, cross);
        yield return new("draft", EngineeringLabel("工程原型", "Engineering prototype"), EngineeringDraft(boardDraft), draft.RawPerformance, 0, true, false, cross, draft.ThermalBlocked);
        foreach (var p in Hardware.Products) {
            if (!IndustryHardwareDesign.HasPlayerInstallBase(p.Blueprint.Form)) continue;
            var quote = HardwareQuote(p.Blueprint, 1, p.CrossArchitecture);
            yield return new("own/" + p.Id, p.Name, p.Blueprint, quote.RawPerformance, p.PlayerUnits, true, p.Retired, p.CrossArchitecture, quote.ThermalBlocked);
        }
        foreach (var f in MarketRivals.Firms.OrderBy(f => f.Name, StringComparer.Ordinal)) {
            foreach (var pair in f.ShippedModels.OrderBy(k => k.Key)) {
                if (pair.Value.FirstShipment > GameMonth || pair.Value.Players <= 0) continue;
                bool current = pair.Key == f.ModelQuarter && IndependentRival(f);
                var board = RivalModelBlueprint(f, pair.Key);
                var raw = current ? Math.Max(1, f.Performance) : CompetitorMaskQuote(f, board).RawPerformance;
                yield return new($"rival/{f.Name}/{pair.Key}", $"{f.Name} · {EngineeringDate(pair.Value.FirstShipment)}", board, raw, pair.Value.Players, false, !current, false);
            }
        }
    }
    internal HardwareEngineeringProfile EvaluateHardwareEngineeringTarget(IndustryPlatformTarget target, HardwareEngineeringWorkload workload)
    {
        if (target == null || workload == null || !HasIndustryCampaign) return null;
        string id = IndustryOsTargetId(target);
        var device = EngineeringDevices().FirstOrDefault(d => d.Id == id);
        return device == null ? null : EngineeringProfile(device, workload, true);
    }
    private HardwareEngineeringProfile EngineeringProfile(HardwareEngineeringTarget target, HardwareEngineeringWorkload workload, bool supplied)
    {
        var b = IndustryOsDeviceProfile(target.Id, target.Board);
        double compiler = supplied ? IndustryTech.ComputeFactor(workload.AssemblyRatio) : HardwareLimits.ComputeFactor;
        double compiled = compiler * (target.Own ? EmpireShipmentPerformance : 1);
        return HardwareEngineeringStack.Profile(b, workload, target.Raw, compiled,
            target.Cross && b.Compatibility == IndustryCompatibility.Translation ? .25 - .10 * HardwareLimits.Maturity : 0,
            !target.Own, b.Risc != Hardware.Draft.Risc, IndustryWallBroken("graphics") ? 1.4 : 1,
            HardwarePreloadOverhead(b));
    }
    // Embeddable on the software/game project page. A null workload runs one fixed reference workload across targets.
    internal void DrawHardwareEngineeringProfiler(VBoxContainer parent, HardwareEngineeringWorkload workload, GameProject project = null)
        => BuildHardwareEngineeringProfiler(parent, workload, project);
    private static string EngineeringMemoryText(double kb) => kb < 1024 ? $"{kb:N0} KB" : $"{kb / 1024:N0} MB";
    private static string EngineeringVerdictText(string verdict, int architecture)
    {
        string bottleneck = Loc.Tr("delay.tech");
        return verdict switch {
            "address" when architecture == 1 => EngineeringLabel("进程超过 64 KB 寻址上限", "Process exceeds the 64 KB address limit"),
            "address" => EngineeringLabel("进程超过 4 GiB 寻址上限", "Process exceeds the 4 GiB address limit"),
            "ram" => EngineeringLabel("物理内存不足且未启用分页", "Insufficient physical RAM without paging"),
            "storage" => bottleneck + " · " + Loc.Tr("industry.tech.metric.bandwidth"),
            "vram" => bottleneck + " · " + Loc.Tr("industry.endgame.wall.memory") + " (VRAM)",
            "dram" => bottleneck + " · " + Loc.Tr("industry.endgame.wall.memory") + " (DRAM)",
            "smp" => bottleneck + " · " + Loc.Tr("industry.os.node.Smp"),
            "cpu" => bottleneck + " · " + Loc.Tr("industry.tech.metric.compute") + " (CPU)",
            "ok" => Loc.Tr("dev.plat_ok"),
            _ => throw new ArgumentOutOfRangeException(nameof(verdict), verdict, null)
        };
    }

    private Action BuildHardwareEngineeringProfiler(VBoxContainer parent, HardwareEngineeringWorkload workload, GameProject project = null)
    {
        if (!HasIndustryCampaign) return () => {};
        var all = EngineeringDevices().ToList();
        List<HardwareEngineeringTarget> MarketShelf() => all.Where(t => !t.Archived && t.Players > 0)
            .OrderByDescending(t => t.Players).ThenBy(t => t.Id, StringComparer.Ordinal).Take(5).ToList();
        var market = MarketShelf();
        string projectTargetId = IndustryOsTargetId(project?.PlatformTarget);
        var projectTarget = projectTargetId == null ? null : all.Find(device => device.Id == projectTargetId);
        var selected = projectTarget ?? market.FirstOrDefault() ?? all[0];
        bool supplied = workload != null;
        workload ??= HardwareEngineeringStack.Typical(selected.Board);
        int group = projectTarget == null ? (market.Count > 0 ? 1 : 0) : selected.Archived ? 2 : selected.Own ? 0 : 1;
        HardwareEngineeringProfile ghost = null;
        var card = WorkspaceUi.Card(parent);
        void Render() {
            WorkspaceUi.Clear(card);
            WorkspaceUi.Heading(card, Loc.Tr("design.engineering.profiler"), selected.Name);
            var tabs = WorkspaceUi.Actions(); card.AddChild(tabs);
            var groups = new[] { all.Where(d => d.Own && !d.Archived).ToList(), market, all.Where(d => d.Archived).ToList() };
            string[] labels = [EngineeringLabel("自家设备", "In-house"), EngineeringLabel("市场前五", "Market top five"), EngineeringLabel("历史档案", "Archive")];
            for (int i = 0; i < groups.Length; i++) { int g = i; EngineeringAction(tabs, labels[i], () => { group = g; selected = groups[g][0]; Render(); }, groups[g].Count > 0 && group != g); }
            var picker = HardwareEngineeringPicker(); var options = groups[group].ToList(); if (!options.Contains(selected)) options.Add(selected); foreach (var d in options) {
                string tier = group != 1 ? "" : d.Raw > market.Average(t => t.Raw) ? EngineeringLabel(" · 发烧级", " · enthusiast") : EngineeringLabel(" · 甜点级", " · mainstream");
                picker.AddItem(d.Name + tier);
            }
            picker.Select(options.FindIndex(d => d.Id == selected.Id)); card.AddChild(picker);
            picker.ItemSelected += idx => { selected = options[(int)idx]; Render(); };
            var pins = WorkspaceUi.Actions(); card.AddChild(pins);
            foreach (var id in Engineering.Pins) if (all.Find(t => t.Id == id) is {} item)
                EngineeringAction(pins, "★ " + item.Name, () => { selected = item; group = item.Archived ? 2 : item.Own ? 0 : 1; Render(); });
            bool pinned = Engineering.Pins.Contains(selected.Id);
            EngineeringAction(pins, pinned ? "★ −" : "☆ +", () => { if (pinned) Engineering.Pins.Remove(selected.Id); else Engineering.Pins.Add(selected.Id); Render(); }, pinned || Engineering.Pins.Count < 5);
            var result = project?.PostRelease == PostReleaseType.Port
                ? IndustryOsProjectProfile(project, IndustryOsDeviceProfile(selected.Id, selected.Board), workload, IndustryTech, selected.Raw, selected.Cross)
                : EngineeringProfile(selected, workload, supplied);
            if (!selected.Own) card.AddChild(WorkspaceUi.Text(EngineeringLabel("已上市机型。旧档缺少型号参数时按该厂商的历史蓝图估算。", "Released device. Missing specifications in older saves are estimated from the manufacturer's historical design."), 13));
            if (group == 1) {
                foreach (var signal in Leadership.Signals.Where(s => s.Source == "expo" && s.Subject == "generation" && s.Quarter <= RivalQuarter && s.Due >= RivalQuarter && s.Resolved < 0 && s.High > 0)
                    .GroupBy(s => s.Firm).Select(g => g.OrderByDescending(s => s.Quarter).First()).OrderBy(s => s.Firm, StringComparer.Ordinal))
                    card.AddChild(WorkspaceUi.Text($"{signal.Firm} · " + EngineeringLabel("展会原型算力估算", "Expo prototype compute estimate") + $" {signal.Low:F0}–{signal.High:F0}", 13));
            }
            var issues = HardwareEngineeringBalance.Nodes.Value.Where(n => result.MissingPlugins.HasFlag(n.Flag)).Select(n => EngineeringLabel(n.Zh,n.Name)).ToList();
            if (result.KernelBlocked) issues.Add(EngineeringLabel("内核依赖未满足", "Kernel prerequisites missing"));
            if (selected.ThermalBlocked) issues.Add(EngineeringLabel("功耗超过散热上限", "Power exceeds the thermal envelope"));
            string verdict = EngineeringVerdictText(result.Verdict, selected.Board.Architecture);
            if (result.Verdict is "address" or "ram") issues.Add(verdict);
            bool caution = result.Pressure > 1 || result.Verdict != "ok" || result.Ram.Margin < .10 || selected.Cross && selected.Board.Compatibility == IndustryCompatibility.Translation;
            string status = issues.Count > 0 ? EngineeringLabel("红灯 · 阻塞", "Red · blocked") + " · " + string.Join(", ",issues) : caution ?
                EngineeringLabel("琥珀灯 · 资源紧张或存在兼容开销", "Amber · resource pressure or compatibility overhead") : EngineeringLabel("绿灯 · 契约满足", "Green · requirements met");
            card.AddChild(WorkspaceUi.Text(status, 14, issues.Count > 0 ? WorkspaceUi.Warn : caution ? new Color("865220") : new Color("176b5e")));
            var buttons = WorkspaceUi.Actions(); card.AddChild(buttons);
            EngineeringAction(buttons, EngineeringLabel("锁定对比基准", "Lock comparison baseline"), () => { ghost = result; Render(); });
            if (ghost != null) EngineeringAction(buttons, EngineeringLabel("清除基准", "Clear baseline"), () => { ghost = null; Render(); });
            string[] resources = ["CPU", $"RAM ({EngineeringMemoryText(result.AddressableMb * 1024)})", "DRAM BW", "VRAM BW", "Storage BW"];
            HardwareEngineeringBar[] bars = [result.Cpu, result.Ram, result.Dram, result.Vram, result.Storage];
            HardwareEngineeringBar[] old = ghost == null ? null : [ghost.Cpu, ghost.Ram, ghost.Dram, ghost.Vram, ghost.Storage];
            for (int i = 0; i < bars.Length; i++) {
                var bar = bars[i];
                bool pressure = result.Pressure > 1 && (i == 0 || i == 2);
                card.AddChild(WorkspaceUi.Text($"{resources[i]}   OS {bar.Os:P0}  /  App {bar.App:P0}  /  Δ {bar.Margin:P0}", 13, bar.Margin < 0 || pressure ? WorkspaceUi.Warn : WorkspaceUi.Ink));
                HardwareEngineeringCharts.Bar(card, "Resource" + i, bar, old?[i], pressure);
            }
            double months = result.PortMonths * HardwareEngineeringPortLabor;
            if (!selected.Own) {
                double rate = _empMgr.Employees.Select(e => (double)e.Salary).Where(pay => pay > 0).DefaultIfEmpty(Employee.StartingPay(0)).Average();
                card.AddChild(WorkspaceUi.Text(EngineeringLabel("移植人工估算（1 人，以平均月薪计）", "Estimated port labor (one person at mean monthly pay)") + $"  ${months * rate:N0}", 13));
            }
            card.AddChild(WorkspaceUi.Text($"{result.Fps} FPS   ·   P_eff {result.Effective:F1}   ·   BW_pressure {result.Pressure:F2}×   ·   {verdict}\n" +
                EngineeringLabel("崩溃风险 / 移植月数", "Crash risk / port months") + $"  {Loc.Tr("mod_risk." + result.Crash)} / {months:F1}\n" +
                EngineeringLabel("核心利用率", "Core utilization") + "  " + string.Join("  ", result.Cores.Select(n => n.ToString("P0")))));
        }
        Render();
        return () => {
            all = EngineeringDevices().ToList();
            market = MarketShelf();
            selected = all.Find(t => t.Id == selected.Id) ?? all[0];
            if (group == 1 && market.Count == 0) group = 0;
            Render();
        };
    }
}
