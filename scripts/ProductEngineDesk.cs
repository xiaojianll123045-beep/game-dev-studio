using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using static GameManager;

public partial class DevMenu
{
    private sealed class EngineRouteDraft
    {
        internal string Primary;
        internal readonly HashSet<string> Reserves = new(StringComparer.Ordinal);
        internal readonly HashSet<string> Systems = new(StringComparer.Ordinal);
        internal readonly HashSet<string> Libraries = new(StringComparer.Ordinal);
        internal EngineRuntimePort Runtime = EngineRuntimePort.Automatic;
        internal readonly TechChoiceList List = new();
        internal EngineCreationPlan Creation() => new(Primary, Reserves.ToArray(), Systems.ToArray(), Libraries.ToArray(), Runtime);
        internal EngineExportPlan Export(string id) => new(id, Reserves.ToArray(), Libraries.ToArray(), Runtime);
    }

    private EngineRouteDraft _engineRoutes = new();

    private string EngineImplementation(string id) => string.IsNullOrEmpty(id) ? "—" : TechHistoryCatalog.Current.FindLanguage(id) is {} l
        ? Loc.Tr(l.NameKey) : _gm.LanguageResearch.Supplement.FindPublishedLanguage(id)?.Plan?.Name ?? id;

    private static string EngineRuntimeLabel(EngineRuntimePort runtime) => runtime switch
    {
        EngineRuntimePort.Native => SoftwareText("原生编译", "Native", "ترجمة أصلية"),
        EngineRuntimePort.SystemRuntime => SoftwareText("系统运行时", "System runtime", "بيئة تشغيل النظام"),
        EngineRuntimePort.BundledRuntime => SoftwareText("捆绑运行时", "Bundled runtime", "بيئة تشغيل مدمجة"),
        _ => SoftwareText("自动选择运行时", "Automatic runtime", "اختيار بيئة التشغيل تلقائياً")
    };

    private string EngineAssignments(EngineTechnicalRelease tech) => string.Join(" · ", tech?.Exports.Select(e =>
        $"{U03System(e.SystemId)}{(e.SystemMajor > 0 ? $" v{e.SystemMajor}" : "")} → {EngineImplementation(e.ImplementationLanguageId ?? tech.LanguageId)} · {EngineRuntimeLabel(e.Runtime)}" +
        (e.LibraryIds is { Length: > 0 } ? $" [{string.Join(", ", e.LibraryIds)}]" : "")) ?? []);

    private void EngineRouteForm(Container parent, EngineRouteDraft draft, Func<Team> crew, Action changed, GameEngine engine = null)
    {
        var form = new VBoxContainer();
        parent.AddChild(form);
        var market = TechMarket.Capture(_gm);
        var ids = _gm.TechAvailability.AvailableSystemIds.Distinct().OrderByDescending(id => market.SystemUnits(id)).ThenBy(id => id, StringComparer.Ordinal).ToArray();
        var langs = new WizardTechnology(_gm).Languages().Where(l => l.Enabled).ToArray();
        if (engine != null) draft.Primary = engine.TechnicalRelease?.LanguageId;
        else if (!langs.Any(l => l.Id == draft.Primary)) draft.Primary = langs.FirstOrDefault()?.Id;
        void Draw()
        {
            WorkspaceUi.Clear(form);
            if (engine == null)
            {
                WorkspaceUi.Heading(form, SoftwareText("首选实现语言", "Primary implementation language", "لغة التنفيذ الأساسية"));
                var primary = U03Pick(form, langs.Select(l => l.Label));
                primary.Selected = Array.FindIndex(langs, l => l.Id == draft.Primary);
                primary.ItemSelected += i => { draft.Primary = langs[(int)i].Id; Draw(); };
            }
            draft.Reserves.RemoveWhere(id => id == draft.Primary || !langs.Any(l => l.Id == id));
            WorkspaceUi.Heading(form, SoftwareText("预备语言（自动分配）", "Reserve languages (automatic)", "اللغات الاحتياطية (تلقائي)"));
            var row = WorkspaceUi.Actions();
            form.AddChild(row);
            foreach (var lang in langs.Where(l => l.Id != draft.Primary))
                ProductToggle(row, lang.Label, draft.Reserves.Contains(lang.Id)).Toggled += on =>
                {
                    if (on) draft.Reserves.Add(lang.Id); else draft.Reserves.Remove(lang.Id);
                    Draw();
                };
            var runtimes = Enum.GetValues<EngineRuntimePort>();
            var runtime = U03Pick(form, runtimes.Select(EngineRuntimeLabel));
            runtime.Selected = Array.IndexOf(runtimes, draft.Runtime);
            runtime.ItemSelected += i => { draft.Runtime = runtimes[(int)i]; Draw(); };
            WorkspaceUi.Heading(form, U03Text("export"));
            var team = crew?.Invoke();
            var choices = ids.Select(id =>
            {
                string reason = engine == null
                    ? _gm.PreviewEngineCreation(new EngineCreationPlan(draft.Primary, draft.Reserves.ToArray(), new[] { id }, null, draft.Runtime), _selectedTechs, team).Reason
                    : _gm.PreviewEngineExport(engine, new EngineExportPlan(id, draft.Reserves.ToArray(), null, draft.Runtime)).Reason;
                return new TechChoiceRow(id, U03System(id), market.SystemUnits(id), reason == null, draft.Systems.Contains(id), reason ?? "");
            }).ToArray();
            draft.Systems.RemoveWhere(id => !choices.Any(c => c.Id == id && c.Compatible));
            draft.List.Add(form, choices.Select(c => c with { Selected = draft.Systems.Contains(c.Id) }), (id, on) =>
            {
                if (engine != null) draft.Systems.Clear();
                if (on) draft.Systems.Add(id); else draft.Systems.Remove(id);
                Draw();
            }, engine != null ? null : selected => { draft.Systems.Clear(); draft.Systems.UnionWith(selected); Draw(); }, "EngineSystemSearch");
            var libraries = _gm.EngineLibraryOptions(draft.Systems).ToArray();
            draft.Libraries.RemoveWhere(id => !libraries.Any(lib => lib.Id == id));
            foreach (var lib in libraries)
                ProductToggle(form, $"{lib.Seller} · {lib.Capability} · ¥{lib.Price:N0}", draft.Libraries.Contains(lib.Id)).Toggled += on =>
                {
                    if (on) draft.Libraries.Add(lib.Id); else draft.Libraries.Remove(lib.Id);
                    changed();
                };
            changed();
        }
        Draw();
    }

    private void EngineExportForm(Container body, GameEngine engine, Action refresh)
    {
        var draft = new EngineRouteDraft();
        draft.Reserves.UnionWith(engine.TechnicalRelease?.ReserveLanguageIds ?? []);
        Action update = null;
        EngineRouteForm(body, draft, null, () => update?.Invoke(), engine);
        update = U03Offer(body, () =>
        {
            if (draft.Systems.Count != 1) return new("", U03Text("export"), null);
            var plan = draft.Export(draft.Systems.Single());
            var q = _gm.PreviewEngineExport(engine, plan);
            return new($"{U03Months(q.CalendarMonths)} · {U03Text("work")} {q.WorkMonths} · ¥{q.Upfront:N0}", q.Reason, () =>
            {
                var fresh = _gm.PreviewEngineExport(engine, plan);
                return fresh.CanStart && fresh.Upfront == q.Upfront && fresh.WorkMonths == q.WorkMonths && fresh.CalendarMonths == q.CalendarMonths && _gm.TryStartEngineExport(engine, plan);
            });
        }, refresh);
    }
}
